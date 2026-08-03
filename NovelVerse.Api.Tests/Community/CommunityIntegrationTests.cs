using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using System.Security.Cryptography;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using NovelVerse.Api.Tests.Identity;
using NovelVerse.Application.Common.Exceptions;
using NovelVerse.Application.Features.Comment.DTO;
using NovelVerse.Application.Features.Comment.Interfaces;
using NovelVerse.Application.Features.Comment.Requests;
using NovelVerse.Application.Features.Comment.Responses;
using NovelVerse.Application.Features.Moderation.Interfaces;
using NovelVerse.Application.Features.Moderation.Requests;
using NovelVerse.Application.Features.Social;
using NovelVerse.Application.Features.Identity.Interfaces;
using NovelVerse.Domain.Entities;
using NovelVerse.Domain.Enums;
using NovelVerse.Infrastructure.Persistence;

namespace NovelVerse.Api.Tests.Community;

public sealed class CommunityIntegrationTests(PostgreSqlIdentityFixture fixture)
    : IClassFixture<PostgreSqlIdentityFixture>
{
    [Fact]
    public async Task StoryRootReplyEditDeleteAndIdempotencyAreAuthoritative()
    {
        var data = await SeedAsync();
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<ICommentService>();
        var counter = scope.ServiceProvider.GetRequiredService<SqlCommandCounter>();

        counter.Reset();
        var root = await service.CreateRootAsync(
            data.AuthorId,
            CommunityTargetIdentity.Story(data.CreatorSlug, data.StorySlug),
            new CreateCommentRequest(" สวัสดี\r\n🙂 ", true),
            "story-root-1",
            default);
        Assert.InRange(counter.TotalCommands, 1, 5);
        Assert.False(root.IsReplay);
        Assert.Equal("สวัสดี\n🙂", root.Comment.Body);
        Assert.True(root.Comment.IsOwnedByViewer);
        Assert.True(root.Comment.CanEdit);
        Assert.True(root.Comment.CanDelete);
        Assert.NotNull(root.Comment.EditTag);
        await Assert.ThrowsAsync<ValidationException>(() => service.EditAsync(
            data.AuthorId, root.Comment.Id, new EditCommentRequest("weak tag must fail"),
            $"W/{root.Comment.EditTag}", default));

        var replay = await service.CreateRootAsync(
            data.AuthorId,
            CommunityTargetIdentity.Story(data.CreatorSlug, data.StorySlug),
            new CreateCommentRequest(" สวัสดี\r\n🙂 ", true),
            "story-root-1",
            default);
        Assert.True(replay.IsReplay);
        Assert.Equal(root.Comment.Id, replay.Comment.Id);
        Assert.True(replay.Comment.IsOwnedByViewer);
        Assert.True(replay.Comment.CanEdit);
        Assert.True(replay.Comment.CanDelete);
        Assert.Equal(root.Comment.EditTag, replay.Comment.EditTag);

        await Assert.ThrowsAsync<ConflictException>(() => service.CreateRootAsync(
            data.AuthorId,
            CommunityTargetIdentity.Story(data.CreatorSlug, data.StorySlug),
            new CreateCommentRequest("different"),
            "story-root-1",
            default));

        counter.Reset();
        var reply = await service.CreateReplyAsync(
            data.AuthorId,
            root.Comment.Id,
            new CreateCommentRequest("reply"),
            "story-reply-1",
            default);
        Assert.InRange(counter.TotalCommands, 1, 4);
        Assert.Equal(root.Comment.Id, reply.Comment.ParentCommentId);

        await Assert.ThrowsAsync<NotFoundException>(() => service.CreateReplyAsync(
            data.AuthorId,
            reply.Comment.Id,
            new CreateCommentRequest("nested"),
            "nested-reply",
            default));

        counter.Reset();
        var roots = await service.ListRootsAsync(
            CommunityTargetIdentity.Story(data.CreatorSlug, data.StorySlug),
            data.AuthorId, CommentSort.Oldest, null, 20, default);
        Assert.Equal(1, counter.ReaderCommands);
        Assert.Single(roots.Items);
        Assert.Equal(1, roots.Items[0].ReplyCount);
        Assert.True(roots.Items[0].IsOwnedByViewer);
        Assert.True(roots.Items[0].CanEdit);
        Assert.True(roots.Items[0].CanDelete);
        Assert.NotNull(roots.Items[0].EditTag);

        counter.Reset();
        var replies = await service.ListRepliesAsync(
            root.Comment.Id, data.AuthorId, null, 20, default);
        Assert.Equal(1, counter.ReaderCommands);
        Assert.Single(replies.Items);
        Assert.True(replies.Items[0].IsOwnedByViewer);
        Assert.True(replies.Items[0].CanEdit);
        Assert.True(replies.Items[0].CanDelete);
        Assert.NotNull(replies.Items[0].EditTag);

        var noOp = await service.EditAsync(
            data.AuthorId, root.Comment.Id,
            new EditCommentRequest("สวัสดี\n🙂", true), root.Comment.EditTag!, default);
        Assert.Equal(root.Comment.EditTag, noOp.EditTag);
        Assert.Null(noOp.EditedAt);

        counter.Reset();
        var edited = await service.EditAsync(
            data.AuthorId, root.Comment.Id,
            new EditCommentRequest("edited"), root.Comment.EditTag!, default);
        Assert.InRange(counter.TotalCommands, 1, 3);
        Assert.NotEqual(root.Comment.EditTag, edited.EditTag);
        Assert.NotNull(edited.EditedAt);
        Assert.True(edited.IsOwnedByViewer);
        Assert.True(edited.CanEdit);
        Assert.True(edited.CanDelete);
        await Assert.ThrowsAsync<ConflictException>(() => service.EditAsync(
            data.AuthorId, root.Comment.Id,
            new EditCommentRequest("stale"), root.Comment.EditTag!, default));

        counter.Reset();
        await service.DeleteAsync(data.AuthorId, root.Comment.Id, edited.EditTag!, default);
        Assert.InRange(counter.TotalCommands, 1, 3);
        var tombstonePage = await service.ListRootsAsync(
            CommunityTargetIdentity.Story(data.CreatorSlug, data.StorySlug),
            data.AuthorId, CommentSort.Newest, null, 20, default);
        Assert.True(Assert.Single(tombstonePage.Items).IsTombstone);
        Assert.Null(tombstonePage.Items[0].Body);
        Assert.False(tombstonePage.Items[0].IsOwnedByViewer);
        Assert.False(tombstonePage.Items[0].CanEdit);
        Assert.False(tombstonePage.Items[0].CanDelete);
        Assert.Null(tombstonePage.Items[0].EditTag);
        var repliesAfterRootDelete = await service.ListRepliesAsync(
            root.Comment.Id, data.AuthorId, null, 20, default);
        var replyAfterRootDelete = Assert.Single(repliesAfterRootDelete.Items);
        Assert.True(replyAfterRootDelete.IsOwnedByViewer);
        Assert.False(replyAfterRootDelete.CanEdit);
        Assert.True(replyAfterRootDelete.CanDelete);
        Assert.NotNull(replyAfterRootDelete.EditTag);
        await service.DeleteAsync(data.AuthorId, root.Comment.Id,
            $"\"comment-{root.Comment.Id:D}-v0\"", default);
    }

    [Fact]
    public async Task ViewerCapabilitiesUseJwtActorStateNotPublicAuthorPresentationOrRole()
    {
        var data = await SeedAsync();
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<ICommentService>();
        var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        var target = CommunityTargetIdentity.Story(data.CreatorSlug, data.StorySlug);
        var root = await service.CreateRootAsync(
            data.AuthorId, target, new("capability root"), "capability-root", default);
        var reply = await service.CreateReplyAsync(
            data.AuthorId, root.Comment.Id, new("capability reply"), "capability-reply", default);

        var now = DateTimeOffset.UtcNow;
        var other = new User(Guid.NewGuid(), now); other.Activate(now);
        var moderator = new User(Guid.NewGuid(), now); moderator.Activate(now);
        moderator.SetRole(UserRole.Moderator, now);
        db.AddRange(
            other,
            moderator,
            new UserProfile(Guid.NewGuid(), other.Id, "Other member", now),
            new UserProfile(Guid.NewGuid(), moderator.Id, "Moderator member", now));
        await db.SaveChangesAsync();

        var anonymousRoot = Assert.Single((await service.ListRootsAsync(
            target, null, CommentSort.Oldest, null, 20, default)).Items);
        AssertCapabilities(anonymousRoot, false, false, false, false);
        var anonymousReply = Assert.Single((await service.ListRepliesAsync(
            root.Comment.Id, null, null, 20, default)).Items);
        AssertCapabilities(anonymousReply, false, false, false, false);

        var ownerRoot = Assert.Single((await service.ListRootsAsync(
            target, data.AuthorId, CommentSort.Oldest, null, 20, default)).Items);
        AssertCapabilities(ownerRoot, true, true, true, true);
        var ownerReply = Assert.Single((await service.ListRepliesAsync(
            root.Comment.Id, data.AuthorId, null, 20, default)).Items);
        Assert.Equal(reply.Comment.Id, ownerReply.Id);
        AssertCapabilities(ownerReply, true, true, true, true);

        foreach (var nonOwner in new[] { other.Id, data.CreatorId, moderator.Id })
        {
            var projection = Assert.Single((await service.ListRootsAsync(
                target, nonOwner, CommentSort.Oldest, null, 20, default)).Items);
            AssertCapabilities(projection, false, false, false, false);
        }
        await Assert.ThrowsAsync<NotFoundException>(() => service.EditAsync(
            other.Id, root.Comment.Id, new("forged edit"), root.Comment.EditTag!, default));
        await Assert.ThrowsAsync<NotFoundException>(() => service.DeleteAsync(
            moderator.Id, root.Comment.Id, root.Comment.EditTag!, default));

        var authorProfile = await db.UserProfiles.SingleAsync(profile => profile.UserId == data.AuthorId);
        authorProfile.Hide(moderator.Id, now.AddSeconds(1));
        await db.SaveChangesAsync();
        var hiddenProfileOwner = Assert.Single((await service.ListRootsAsync(
            target, data.AuthorId, CommentSort.Oldest, null, 20, default)).Items);
        Assert.Equal("NovelVerse member", hiddenProfileOwner.Author?.DisplayName);
        Assert.Null(hiddenProfileOwner.Author?.CreatorSlug);
        AssertCapabilities(hiddenProfileOwner, true, true, true, true);
        var hiddenProfileOther = Assert.Single((await service.ListRootsAsync(
            target, other.Id, CommentSort.Oldest, null, 20, default)).Items);
        Assert.Equal("NovelVerse member", hiddenProfileOther.Author?.DisplayName);
        AssertCapabilities(hiddenProfileOther, false, false, false, false);

        await db.Users.Where(user => user.Id == data.AuthorId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(
                user => user.Status, UserStatus.Suspended));
        var inactiveOwner = Assert.Single((await service.ListRootsAsync(
            target, data.AuthorId, CommentSort.Oldest, null, 20, default)).Items);
        AssertCapabilities(inactiveOwner, true, false, false, false);

        var crossActorKey = await service.CreateRootAsync(
            other.Id, target, new("other actor same key"), "capability-root", default);
        AssertCapabilities(crossActorKey.Comment, true, true, true, true);
        var authorViewOfOther = (await service.ListRootsAsync(
            target, data.AuthorId, CommentSort.Oldest, null, 20, default)).Items
            .Single(comment => comment.Id == crossActorKey.Comment.Id);
        AssertCapabilities(authorViewOfOther, false, false, false, false);
        var otherViewOfOther = (await service.ListRootsAsync(
            target, other.Id, CommentSort.Oldest, null, 20, default)).Items
            .Single(comment => comment.Id == crossActorKey.Comment.Id);
        AssertCapabilities(otherViewOfOther, true, true, true, true);
    }

    [Fact]
    public async Task LifecycleProjectionNeverLeaksCapabilitiesOrEditTags()
    {
        var data = await SeedAsync();
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<ICommentService>();
        var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        var target = CommunityTargetIdentity.Story(data.CreatorSlug, data.StorySlug);

        var hidden = await service.CreateRootAsync(
            data.AuthorId, target, new("hidden root"), "lifecycle-hidden", default);
        var hiddenEntity = await db.Comments.SingleAsync(comment => comment.Id == hidden.Comment.Id);
        hiddenEntity.Hide(data.CreatorId, DateTimeOffset.UtcNow);
        await db.SaveChangesAsync();
        var afterHide = await service.ListRootsAsync(
            target, data.AuthorId, CommentSort.Oldest, null, 20, default);
        Assert.DoesNotContain(afterHide.Items, comment => comment.Id == hidden.Comment.Id);

        var accountRoot = await service.CreateRootAsync(
            data.AuthorId, target, new("account root"), "lifecycle-account-root", default);
        _ = await service.CreateReplyAsync(
            data.AuthorId, accountRoot.Comment.Id, new("preserved reply"),
            "lifecycle-account-reply", default);
        var accountEntity = await db.Comments.SingleAsync(comment => comment.Id == accountRoot.Comment.Id);
        accountEntity.PrepareAccountTombstone(DateTimeOffset.UtcNow.AddSeconds(1));
        await db.SaveChangesAsync();
        var accountProjection = Assert.Single((await service.ListRootsAsync(
            target, data.AuthorId, CommentSort.Oldest, null, 20, default)).Items,
            comment => comment.Id == accountRoot.Comment.Id);
        Assert.True(accountProjection.IsTombstone);
        Assert.Null(accountProjection.Author);
        Assert.Null(accountProjection.Body);
        AssertCapabilities(accountProjection, false, false, false, false);

        var replyRoot = await service.CreateRootAsync(
            data.AuthorId, target, new("reply root"), "lifecycle-reply-root", default);
        var deletedReply = await service.CreateReplyAsync(
            data.AuthorId, replyRoot.Comment.Id, new("deleted reply"),
            "lifecycle-deleted-reply", default);
        await service.DeleteAsync(
            data.AuthorId, deletedReply.Comment.Id, deletedReply.Comment.EditTag!, default);
        var replyPage = await service.ListRepliesAsync(
            replyRoot.Comment.Id, data.AuthorId, null, 20, default);
        Assert.DoesNotContain(replyPage.Items, comment => comment.Id == deletedReply.Comment.Id);
    }

    [Fact]
    public async Task EpisodeTargetAndLifecycleConcealmentAreEnforced()
    {
        var data = await SeedAsync(EpisodeVisibility.Unlisted);
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<ICommentService>();
        var target = CommunityTargetIdentity.Episode(data.CreatorSlug, data.StorySlug, data.EpisodeSlug);
        var created = await service.CreateRootAsync(
            data.AuthorId, target, new CreateCommentRequest("direct unlisted"), "episode-root-1", default);
        Assert.NotNull(created.Comment.EditTag);

        var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        await db.Episodes.Where(episode => episode.Id == data.EpisodeId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(
                episode => episode.ModerationVisibility, ModerationVisibility.Hidden));
        await Assert.ThrowsAsync<NotFoundException>(() =>
            service.ListRootsAsync(target, null, CommentSort.Oldest, null, 20, default));
        await Assert.ThrowsAsync<NotFoundException>(() => service.EditAsync(
            data.AuthorId, created.Comment.Id, new EditCommentRequest("concealed"),
            created.Comment.EditTag!, default));
    }

    [Fact]
    public async Task DatabaseTriggerRejectsReplyToReplyAndCrossThreadParent()
    {
        var first = await SeedAsync();
        var second = await SeedAsync();
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<ICommentService>();
        var firstRoot = await service.CreateRootAsync(first.AuthorId,
            CommunityTargetIdentity.Story(first.CreatorSlug, first.StorySlug),
            new("first"), "trigger-first", default);
        var firstReply = await service.CreateReplyAsync(first.AuthorId, firstRoot.Comment.Id,
            new("reply"), "trigger-reply", default);
        var secondRoot = await service.CreateRootAsync(second.AuthorId,
            CommunityTargetIdentity.Story(second.CreatorSlug, second.StorySlug),
            new("second"), "trigger-second", default);

        var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        var firstThread = await db.Comments.Where(comment => comment.Id == firstRoot.Comment.Id)
            .Select(comment => comment.ThreadId).SingleAsync();
        var hash = new byte[32];
        hash[0] = 1;
        db.Comments.Add(Comment.CreateReply(Guid.NewGuid(), firstThread, firstReply.Comment.Id,
            first.AuthorId, "nested", false, hash, SHA256.HashData("nested"u8), DateTimeOffset.UtcNow));
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        db.ChangeTracker.Clear();

        var secondThread = await db.Comments.Where(comment => comment.Id == secondRoot.Comment.Id)
            .Select(comment => comment.ThreadId).SingleAsync();
        hash[0] = 2;
        db.Comments.Add(Comment.CreateReply(Guid.NewGuid(), secondThread, firstRoot.Comment.Id,
            second.AuthorId, "cross", false, hash, SHA256.HashData("cross"u8), DateTimeOffset.UtcNow));
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task CursorIsStableTargetBoundAndStrictlyValidated()
    {
        var first = await SeedAsync();
        var second = await SeedAsync();
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<ICommentService>();
        for (var index = 0; index < 3; index++)
        {
            await service.CreateRootAsync(first.AuthorId,
                CommunityTargetIdentity.Story(first.CreatorSlug, first.StorySlug),
                new($"comment {index}"), $"cursor-{index}", default);
        }

        var firstPage = await service.ListRootsAsync(
            CommunityTargetIdentity.Story(first.CreatorSlug, first.StorySlug),
            null, CommentSort.Oldest, null, 2, default);
        Assert.Equal(2, firstPage.Items.Count);
        Assert.True(firstPage.HasMore);
        Assert.NotNull(firstPage.NextCursor);
        var secondPage = await service.ListRootsAsync(
            CommunityTargetIdentity.Story(first.CreatorSlug, first.StorySlug),
            null, CommentSort.Oldest, firstPage.NextCursor, 2, default);
        Assert.Single(secondPage.Items);
        Assert.Empty(firstPage.Items.Select(item => item.Id).Intersect(secondPage.Items.Select(item => item.Id)));

        await Assert.ThrowsAsync<ValidationException>(() => service.ListRootsAsync(
            CommunityTargetIdentity.Story(second.CreatorSlug, second.StorySlug),
            null, CommentSort.Oldest, firstPage.NextCursor, 2, default));
        var tampered = firstPage.NextCursor![..^1] + (firstPage.NextCursor[^1] == 'A' ? 'B' : 'A');
        await Assert.ThrowsAsync<ValidationException>(() => service.ListRootsAsync(
            CommunityTargetIdentity.Story(first.CreatorSlug, first.StorySlug),
            null, CommentSort.Oldest, tampered, 2, default));
    }

    [Fact]
    public async Task ConcurrentSameKeyCreatesExactlyOneCommentAndOneThread()
    {
        var data = await SeedAsync();
        async Task<Guid> Create()
        {
            await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
            var service = scope.ServiceProvider.GetRequiredService<ICommentService>();
            return (await service.CreateRootAsync(data.AuthorId,
                CommunityTargetIdentity.Story(data.CreatorSlug, data.StorySlug),
                new("concurrent"), "concurrent-key", default)).Comment.Id;
        }

        var ids = await Task.WhenAll(Create(), Create());
        Assert.Equal(ids[0], ids[1]);
        await using var verification = fixture.RequireFactory().Services.CreateAsyncScope();
        var db = verification.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        Assert.Equal(1, await db.Comments.CountAsync(comment => comment.Id == ids[0]));
        Assert.Equal(1, await db.CommunityThreads.CountAsync(thread => thread.StoryId != null &&
            db.Comments.Any(comment => comment.ThreadId == thread.Id && comment.Id == ids[0])));
    }

    [Fact]
    public async Task ConcurrentEditsFromOneVersionProduceOneWinnerAndLatestRetryState()
    {
        var data = await SeedAsync();
        Guid commentId;
        string editTag;
        await using (var createScope = fixture.RequireFactory().Services.CreateAsyncScope())
        {
            var created = await createScope.ServiceProvider.GetRequiredService<ICommentService>()
                .CreateRootAsync(data.AuthorId,
                    CommunityTargetIdentity.Story(data.CreatorSlug, data.StorySlug),
                    new("before"), "edit-race-root", default);
            commentId = created.Comment.Id;
            editTag = created.Comment.EditTag!;
        }

        async Task<(string Body, Exception? Error)> Edit(string body)
        {
            try
            {
                await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
                var response = await scope.ServiceProvider.GetRequiredService<ICommentService>()
                    .EditAsync(data.AuthorId, commentId, new(body), editTag, default);
                return (response.Body!, null);
            }
            catch (Exception exception)
            {
                return (body, exception);
            }
        }

        var outcomes = await Task.WhenAll(Edit("winner-a"), Edit("winner-b"));
        Assert.Single(outcomes, outcome => outcome.Error is null);
        Assert.IsType<ConflictException>(Assert.Single(outcomes, outcome => outcome.Error is not null).Error);
        await using var verification = fixture.RequireFactory().Services.CreateAsyncScope();
        var persisted = await verification.ServiceProvider.GetRequiredService<NovelVerseDbContext>()
            .Comments.Where(comment => comment.Id == commentId)
            .Select(comment => new { comment.Body, comment.Version })
            .SingleAsync();
        Assert.Contains(persisted.Body, new[] { "winner-a", "winner-b" });
        Assert.Equal(1, persisted.Version);
    }

    [Fact]
    public async Task InactiveAndIncompleteActorsCannotWriteAndWrongTargetIsConcealed()
    {
        var data = await SeedAsync();
        Guid pendingId;
        Guid incompleteId;
        await using (var seedScope = fixture.RequireFactory().Services.CreateAsyncScope())
        {
            var db = seedScope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
            var now = DateTimeOffset.UtcNow;
            var pending = new User(Guid.NewGuid(), now);
            var incomplete = new User(Guid.NewGuid(), now); incomplete.Activate(now);
            db.AddRange(pending, incomplete);
            await db.SaveChangesAsync();
            pendingId = pending.Id;
            incompleteId = incomplete.Id;
        }

        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<ICommentService>();
        var target = CommunityTargetIdentity.Story(data.CreatorSlug, data.StorySlug);
        await Assert.ThrowsAsync<ForbiddenException>(() => service.CreateRootAsync(
            pendingId, target, new("pending"), "pending-key", default));
        await Assert.ThrowsAsync<ForbiddenException>(() => service.CreateRootAsync(
            incompleteId, target, new("incomplete"), "incomplete-key", default));
        await Assert.ThrowsAsync<NotFoundException>(() => service.ListRootsAsync(
            CommunityTargetIdentity.Story("wrong-creator", data.StorySlug),
            null, CommentSort.Oldest, null, 20, default));
    }

    [Fact]
    public async Task ReplyRacingRootDeleteProducesOnlyAValidSerializedOutcome()
    {
        var data = await SeedAsync();
        Guid rootId;
        string editTag;
        await using (var createScope = fixture.RequireFactory().Services.CreateAsyncScope())
        {
            var created = await createScope.ServiceProvider.GetRequiredService<ICommentService>()
                .CreateRootAsync(data.AuthorId,
                    CommunityTargetIdentity.Story(data.CreatorSlug, data.StorySlug),
                    new("race root"), "reply-delete-root", default);
            rootId = created.Comment.Id;
            editTag = created.Comment.EditTag!;
        }

        async Task<Exception?> Reply()
        {
            try
            {
                await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<ICommentService>()
                    .CreateReplyAsync(data.AuthorId, rootId, new("racing reply"),
                        "reply-delete-reply", default);
                return null;
            }
            catch (Exception exception) { return exception; }
        }
        async Task<Exception?> Delete()
        {
            try
            {
                await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<ICommentService>()
                    .DeleteAsync(data.AuthorId, rootId, editTag, default);
                return null;
            }
            catch (Exception exception) { return exception; }
        }

        var outcomes = await Task.WhenAll(Reply(), Delete());
        Assert.Null(outcomes[1]);
        Assert.True(outcomes[0] is null or NotFoundException);
        await using var verification = fixture.RequireFactory().Services.CreateAsyncScope();
        var db = verification.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        var root = await db.Comments.SingleAsync(comment => comment.Id == rootId);
        Assert.Equal(CommentDeletionKind.Author, root.DeletionKind);
        var replies = await db.Comments.CountAsync(comment => comment.ParentCommentId == rootId);
        Assert.Equal(outcomes[0] is null ? 1 : 0, replies);
    }

    [Fact]
    public async Task TargetHideRacingCreateNeverProjectsACommentForTheHiddenTarget()
    {
        var data = await SeedAsync();
        async Task<Exception?> Create()
        {
            try
            {
                await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<ICommentService>()
                    .CreateRootAsync(data.AuthorId,
                        CommunityTargetIdentity.Story(data.CreatorSlug, data.StorySlug),
                        new("hide race"), "hide-race-key", default);
                return null;
            }
            catch (Exception exception) { return exception; }
        }
        async Task Hide()
        {
            await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>()
                .Stories.Where(story => story.Slug == data.StorySlug)
                .ExecuteUpdateAsync(setters => setters.SetProperty(
                    story => story.ModerationVisibility, ModerationVisibility.Hidden));
        }

        var create = Create();
        var hide = Hide();
        await Task.WhenAll(create, hide);
        Assert.True(await create is null or NotFoundException);
        await using var verification = fixture.RequireFactory().Services.CreateAsyncScope();
        await Assert.ThrowsAsync<NotFoundException>(() => verification.ServiceProvider
            .GetRequiredService<ICommentService>()
            .ListRootsAsync(
                CommunityTargetIdentity.Story(data.CreatorSlug, data.StorySlug),
                null, CommentSort.Oldest, null, 20, default));
    }

    [Fact]
    public async Task AnonymousHttpReadIsNoStoreInvalidCredentialsAre401AndOpenApiIsExact()
    {
        var data = await SeedAsync();
        var path = $"/api/v1/stories/{data.CreatorSlug}/{data.StorySlug}/comments";
        string ownerAccessToken;
        await using (var setup = fixture.RequireFactory().Services.CreateAsyncScope())
        {
            var service = setup.ServiceProvider.GetRequiredService<ICommentService>();
            _ = await service.CreateRootAsync(
                data.AuthorId,
                CommunityTargetIdentity.Story(data.CreatorSlug, data.StorySlug),
                new("viewer-aware HTTP root"),
                "viewer-http-root",
                default);
            var db = setup.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
            var author = await db.Users.SingleAsync(user => user.Id == data.AuthorId);
            ownerAccessToken = setup.ServiceProvider.GetRequiredService<ITokenService>()
                .CreateTokenPair(author).AccessToken;
        }
        var client = fixture.RequireFactory().CreateClient();
        using var response = await client.GetAsync(path);
        var responseBody = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, responseBody);
        Assert.Contains("no-store", response.Headers.CacheControl!.ToString(), StringComparison.OrdinalIgnoreCase);
        using (var anonymousJson = JsonDocument.Parse(responseBody))
        {
            var comment = anonymousJson.RootElement.GetProperty("items")[0];
            Assert.False(comment.GetProperty("isOwnedByViewer").GetBoolean());
            Assert.False(comment.GetProperty("canEdit").GetBoolean());
            Assert.False(comment.GetProperty("canDelete").GetBoolean());
            Assert.Equal(JsonValueKind.Null, comment.GetProperty("editTag").ValueKind);
            Assert.Equal(0, comment.GetProperty("likeCount").GetInt32());
            Assert.False(comment.GetProperty("isLikedByViewer").GetBoolean());
            Assert.False(comment.GetProperty("canLike").GetBoolean());
        }

        using var ownerRequest = new HttpRequestMessage(HttpMethod.Get, path);
        ownerRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ownerAccessToken);
        using var ownerResponse = await client.SendAsync(ownerRequest);
        Assert.Equal(HttpStatusCode.OK, ownerResponse.StatusCode);
        using (var ownerJson = JsonDocument.Parse(await ownerResponse.Content.ReadAsStringAsync()))
        {
            var comment = ownerJson.RootElement.GetProperty("items")[0];
            Assert.True(comment.GetProperty("isOwnedByViewer").GetBoolean());
            Assert.True(comment.GetProperty("canEdit").GetBoolean());
            Assert.True(comment.GetProperty("canDelete").GetBoolean());
            Assert.Equal(JsonValueKind.String, comment.GetProperty("editTag").ValueKind);
        }

        using var invalid = new HttpRequestMessage(HttpMethod.Get, path);
        invalid.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "not-a-jwt");
        using var invalidResponse = await client.SendAsync(invalid);
        Assert.Equal(HttpStatusCode.Unauthorized, invalidResponse.StatusCode);
        Assert.Equal("application/problem+json", invalidResponse.Content.Headers.ContentType?.MediaType);

        using var preflight = new HttpRequestMessage(HttpMethod.Options, path);
        preflight.Headers.TryAddWithoutValidation("Origin", "http://localhost:3000");
        preflight.Headers.TryAddWithoutValidation("Access-Control-Request-Method", "POST");
        preflight.Headers.TryAddWithoutValidation(
            "Access-Control-Request-Headers", "idempotency-key,if-match");
        using var preflightResponse = await client.SendAsync(preflight);
        Assert.Equal(HttpStatusCode.NoContent, preflightResponse.StatusCode);
        var allowedHeaders = string.Join(',', preflightResponse.Headers.GetValues("Access-Control-Allow-Headers"));
        Assert.Contains("idempotency-key", allowedHeaders, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("if-match", allowedHeaders, StringComparison.OrdinalIgnoreCase);

        using var corsRead = new HttpRequestMessage(HttpMethod.Get, path);
        corsRead.Headers.TryAddWithoutValidation("Origin", "http://localhost:3000");
        using var corsResponse = await client.SendAsync(corsRead);
        var exposedHeaders = string.Join(',', corsResponse.Headers.GetValues("Access-Control-Expose-Headers"));
        Assert.Contains("retry-after", exposedHeaders, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("etag", exposedHeaders, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("idempotent-replay", exposedHeaders, StringComparison.OrdinalIgnoreCase);

        using var openApi = JsonDocument.Parse(await client.GetStringAsync("/openapi/v1.json"));
        var paths = openApi.RootElement.GetProperty("paths");
        Assert.True(paths.TryGetProperty("/api/v1/stories/{creatorSlug}/{storySlug}/comments", out var story));
        Assert.True(story.TryGetProperty("get", out var get));
        Assert.True(story.TryGetProperty("post", out var post));
        Assert.False(get.TryGetProperty("security", out _));
        Assert.True(post.TryGetProperty("security", out _));
        foreach (var status in new[] { "200", "201", "400", "401", "403", "404", "409", "413", "429", "500" })
            Assert.True(post.GetProperty("responses").TryGetProperty(status, out _), status);
        Assert.True(paths.TryGetProperty("/api/v1/comments/{commentId}/replies", out _));
        Assert.True(paths.TryGetProperty("/api/v1/comments/{commentId}", out _));
        Assert.True(paths.TryGetProperty("/api/v1/comments/{commentId}/like", out var likePath));
        Assert.True(likePath.TryGetProperty("put", out var putLike));
        Assert.True(likePath.TryGetProperty("delete", out var deleteLike));
        Assert.True(putLike.TryGetProperty("security", out _));
        Assert.True(deleteLike.TryGetProperty("security", out _));
        foreach (var operation in new[] { putLike, deleteLike })
            foreach (var status in new[] { "200", "400", "401", "403", "404", "429", "500" })
                Assert.True(operation.GetProperty("responses").TryGetProperty(status, out _), status);
        Assert.True(paths.TryGetProperty("/api/v1/comments/{commentId}/reports", out var reportPath));
        Assert.True(reportPath.TryGetProperty("post", out var postReport));
        Assert.True(postReport.TryGetProperty("security", out _));
        foreach (var status in new[] { "201", "400", "401", "403", "404", "409", "413", "429", "500" })
            Assert.True(postReport.GetProperty("responses").TryGetProperty(status, out _), status);
        var commentSchema = openApi.RootElement.GetProperty("components")
            .GetProperty("schemas").GetProperty("CommentResponse");
        var required = commentSchema.GetProperty("required")
            .EnumerateArray().Select(item => item.GetString()).ToArray();
        foreach (var field in new[] { "isOwnedByViewer", "canEdit", "canDelete", "isLikedByViewer", "canLike" })
        {
            Assert.Contains(field, required);
            Assert.Equal("boolean", commentSchema.GetProperty("properties")
                .GetProperty(field).GetProperty("type").GetString());
        }
        var likeCountType = commentSchema.GetProperty("properties")
            .GetProperty("likeCount").GetProperty("type");
        Assert.Contains("integer", likeCountType.ValueKind == JsonValueKind.Array
            ? likeCountType.EnumerateArray().Select(item => item.GetString()).ToArray()
            : [likeCountType.GetString()]);
        var editTagTypes = commentSchema.GetProperty("properties").GetProperty("editTag")
            .GetProperty("type").EnumerateArray().Select(item => item.GetString()).ToArray();
        Assert.Contains("null", editTagTypes);
        Assert.Contains("string", editTagTypes);
        var json = openApi.RootElement.GetRawText();
        Assert.DoesNotContain("authorUserId", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("viewerUserId", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("idempotencyKeyHash", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(paths.EnumerateObject(), property =>
            property.Name.Contains("/reviews", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(paths.EnumerateObject(), property =>
            property.Name.Contains("/notifications", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task CommunityRateLimitDefaultsMatchAdrAndOverridesRejectWithoutSideEffects()
    {
        await using (var defaultsScope = fixture.RequireFactory().Services.CreateAsyncScope())
        {
            var configuration = defaultsScope.ServiceProvider.GetRequiredService<IConfiguration>();
            Assert.Equal(5, configuration.GetValue<int>("RateLimits:CommunityCreateTokenLimit"));
            Assert.Equal(120, configuration.GetValue<int>("RateLimits:CommunityCreateRefillSeconds"));
            Assert.Equal(10, configuration.GetValue<int>("RateLimits:CommunityEditTokenLimit"));
            Assert.Equal(60, configuration.GetValue<int>("RateLimits:CommunityEditRefillSeconds"));
            Assert.Equal(10, configuration.GetValue<int>("RateLimits:CommunityDeleteTokenLimit"));
            Assert.Equal(60, configuration.GetValue<int>("RateLimits:CommunityDeleteRefillSeconds"));
            Assert.Equal(30, configuration.GetValue<int>("RateLimits:CommunityLikeTokenLimit"));
            Assert.Equal(12, configuration.GetValue<int>("RateLimits:CommunityLikeRefillSeconds"));
            Assert.Equal(5, configuration.GetValue<int>("RateLimits:CommunityReportTokenLimit"));
            Assert.Equal(4320, configuration.GetValue<int>("RateLimits:CommunityReportRefillSeconds"));
        }

        var data = await SeedAsync();
        Guid rootId;
        string firstToken;
        string secondToken;
        await using (var setup = fixture.RequireFactory().Services.CreateAsyncScope())
        {
            var db = setup.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
            var comments = setup.ServiceProvider.GetRequiredService<ICommentService>();
            var now = DateTimeOffset.UtcNow;
            var first = new User(Guid.NewGuid(), now); first.Activate(now);
            var second = new User(Guid.NewGuid(), now); second.Activate(now);
            db.AddRange(first, second,
                new UserProfile(Guid.NewGuid(), first.Id, "Limiter first", now),
                new UserProfile(Guid.NewGuid(), second.Id, "Limiter second", now));
            await db.SaveChangesAsync();
            rootId = (await comments.CreateRootAsync(data.AuthorId,
                CommunityTargetIdentity.Story(data.CreatorSlug, data.StorySlug),
                new("Rate target"), "rate-target", default)).Comment.Id;
            var tokens = setup.ServiceProvider.GetRequiredService<ITokenService>();
            firstToken = tokens.CreateTokenPair(first).AccessToken;
            secondToken = tokens.CreateTokenPair(second).AccessToken;
        }

        using var limitedFactory = fixture.RequireFactory().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("RateLimits:CommunityLikeTokenLimit", "2");
            builder.UseSetting("RateLimits:CommunityLikeRefillSeconds", "3600");
        });
        var client = limitedFactory.CreateClient();
        async Task<HttpResponseMessage> Like(string token)
        {
            var request = new HttpRequestMessage(HttpMethod.Put, $"/api/v1/comments/{rootId}/like");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            return await client.SendAsync(request);
        }

        using var firstSuccess = await Like(firstToken);
        Assert.Equal(HttpStatusCode.OK, firstSuccess.StatusCode);
        using var publicRead = await client.GetAsync(
            $"/api/v1/stories/{data.CreatorSlug}/{data.StorySlug}/comments");
        Assert.Equal(HttpStatusCode.OK, publicRead.StatusCode);
        using var secondSuccess = await Like(firstToken);
        Assert.Equal(HttpStatusCode.OK, secondSuccess.StatusCode);
        using var rejected = await Like(firstToken);
        Assert.Equal(HttpStatusCode.TooManyRequests, rejected.StatusCode);
        Assert.True(rejected.Headers.TryGetValues("Retry-After", out var retryValues));
        Assert.True(int.TryParse(Assert.Single(retryValues), out var retryAfter) && retryAfter > 0);
        Assert.Equal("application/problem+json", rejected.Content.Headers.ContentType?.MediaType);
        using var independent = await Like(secondToken);
        Assert.Equal(HttpStatusCode.OK, independent.StatusCode);

        await using var verifyScope = fixture.RequireFactory().Services.CreateAsyncScope();
        var verify = verifyScope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        Assert.Equal(2, await verify.CommentLikes.CountAsync(x => x.CommentId == rootId));
    }

    [Fact]
    public async Task CommentEvidenceDatabaseConstraintsBindExactReportTargetAndHashLength()
    {
        var data = await SeedAsync();
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var comments = scope.ServiceProvider.GetRequiredService<ICommentService>();
        var reports = scope.ServiceProvider.GetRequiredService<IModerationReportService>();
        var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        var now = DateTimeOffset.UtcNow;
        var storyTarget = ModerationTargetType.Story.ToString();
        var commentTarget = ModerationTargetType.Comment.ToString();
        var spamReason = ModerationReason.Spam.ToString();
        var openStatus = ModerationReportStatus.Open.ToString();
        const string evidenceBody = "evidence";
        var reporter = new User(Guid.NewGuid(), now); reporter.Activate(now);
        db.AddRange(reporter, new UserProfile(Guid.NewGuid(), reporter.Id, "Constraint reporter", now));
        await db.SaveChangesAsync();
        var target = CommunityTargetIdentity.Story(data.CreatorSlug, data.StorySlug);
        var first = await comments.CreateRootAsync(data.AuthorId, target, new("first evidence"), "evidence-first", default);
        var second = await comments.CreateRootAsync(data.AuthorId, target, new("second evidence"), "evidence-second", default);
        var valid = await reports.SubmitCommentAsync(reporter.Id, first.Comment.Id,
            new(ModerationReason.Spam, null), default);

        var stored = await db.CommentReportEvidence.AsNoTracking().SingleAsync(x => x.ReportId == valid.Id);
        Assert.Equal(ModerationTargetType.Comment, stored.TargetType);
        Assert.Equal(first.Comment.Id, stored.CommentId);
        Assert.Equal(32, stored.IntegrityHash.Length);

        var mismatch = await Assert.ThrowsAsync<PostgresException>(async () =>
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE comment_report_evidence SET comment_id = {second.Comment.Id} WHERE report_id = {valid.Id}"));
        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, mismatch.SqlState);

        var storyReportId = Guid.NewGuid();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO moderation_reports
                (id, reporter_user_id, target_type, target_id, reason, status, created_at, updated_at, version)
            VALUES
                ({storyReportId}, {reporter.Id}, {storyTarget}, {data.CreatorId}, {spamReason}, {openStatus}, {now}, {now}, 0)
            """);
        var nonComment = await Assert.ThrowsAsync<PostgresException>(async () =>
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO comment_report_evidence
                    (report_id, comment_id, target_type, body_snapshot, is_spoiler,
                     comment_created_at, evidence_created_at, integrity_hash)
                VALUES
                    ({storyReportId}, {first.Comment.Id}, {commentTarget}, {evidenceBody}, false,
                     {now}, {now}, {new byte[32]})
                """));
        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, nonComment.SqlState);

        var hashReportId = Guid.NewGuid();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO moderation_reports
                (id, reporter_user_id, target_type, target_id, reason, status, created_at, updated_at, version)
            VALUES
                ({hashReportId}, {reporter.Id}, {commentTarget}, {second.Comment.Id}, {spamReason}, {openStatus}, {now}, {now}, 0)
            """);
        var shortHash = await Assert.ThrowsAsync<PostgresException>(async () =>
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO comment_report_evidence
                    (report_id, comment_id, target_type, body_snapshot, is_spoiler,
                     comment_created_at, evidence_created_at, integrity_hash)
                VALUES
                    ({hashReportId}, {second.Comment.Id}, {commentTarget}, {evidenceBody}, false,
                     {now}, {now}, {new byte[31]})
                """));
        Assert.Equal(PostgresErrorCodes.CheckViolation, shortHash.SqlState);

        var duplicate = await Assert.ThrowsAsync<PostgresException>(async () =>
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO comment_report_evidence
                    (report_id, comment_id, target_type, body_snapshot, is_spoiler,
                     comment_created_at, evidence_created_at, integrity_hash)
                VALUES
                    ({valid.Id}, {first.Comment.Id}, {commentTarget}, {evidenceBody}, false,
                     {now}, {now}, {new byte[32]})
                """));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, duplicate.SqlState);
    }

    [Fact]
    public async Task CommentLikesAreIdempotentConcurrentDerivedAndViewerAware()
    {
        var data = await SeedAsync();
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var comments = scope.ServiceProvider.GetRequiredService<ICommentService>();
        var interactions = scope.ServiceProvider.GetRequiredService<ICommunityInteractionService>();
        var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        var now = DateTimeOffset.UtcNow;
        var pendingStatus = UserStatus.PendingLegalAcceptance.ToString();
        var activeStatus = UserStatus.Active.ToString();
        var viewer = new User(Guid.NewGuid(), now); viewer.Activate(now);
        db.AddRange(viewer, new UserProfile(Guid.NewGuid(), viewer.Id, "Like viewer", now));
        await db.SaveChangesAsync();
        var target = CommunityTargetIdentity.Story(data.CreatorSlug, data.StorySlug);
        var root = await comments.CreateRootAsync(data.AuthorId, target, new("Like target"), "like-target", default);

        async Task<CommentLikeResponse> LikeInScope()
        {
            await using var concurrentScope = fixture.RequireFactory().Services.CreateAsyncScope();
            return await concurrentScope.ServiceProvider.GetRequiredService<ICommunityInteractionService>()
                .LikeAsync(viewer.Id, root.Comment.Id, default);
        }
        async Task<CommentLikeResponse> UnlikeInScope()
        {
            await using var concurrentScope = fixture.RequireFactory().Services.CreateAsyncScope();
            return await concurrentScope.ServiceProvider.GetRequiredService<ICommunityInteractionService>()
                .UnlikeAsync(viewer.Id, root.Comment.Id, default);
        }
        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => LikeInScope()));
        Assert.All(results, result => Assert.Equal(1, result.LikeCount));
        Assert.Single(await db.CommentLikes.Where(x => x.CommentId == root.Comment.Id).ToArrayAsync());

        var anonymous = Assert.Single((await comments.ListRootsAsync(
            target, null, CommentSort.Oldest, null, 20, default)).Items);
        Assert.Equal(1, anonymous.LikeCount);
        Assert.False(anonymous.IsLikedByViewer);
        Assert.False(anonymous.CanLike);
        var liked = Assert.Single((await comments.ListRootsAsync(
            target, viewer.Id, CommentSort.Oldest, null, 20, default)).Items);
        Assert.True(liked.IsLikedByViewer);
        Assert.True(liked.CanLike);
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE users SET status = {pendingStatus} WHERE id = {viewer.Id}");
        var ineligibleLiked = Assert.Single((await comments.ListRootsAsync(
            target, viewer.Id, CommentSort.Oldest, null, 20, default)).Items);
        Assert.True(ineligibleLiked.IsLikedByViewer);
        Assert.False(ineligibleLiked.CanLike);
        await Assert.ThrowsAsync<ForbiddenException>(() =>
            interactions.UnlikeAsync(viewer.Id, root.Comment.Id, default));
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE users SET status = {activeStatus} WHERE id = {viewer.Id}");
        var owner = Assert.Single((await comments.ListRootsAsync(
            target, data.AuthorId, CommentSort.Oldest, null, 20, default)).Items);
        Assert.False(owner.CanLike);
        await Assert.ThrowsAsync<ValidationException>(() =>
            interactions.LikeAsync(data.AuthorId, root.Comment.Id, default));

        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => UnlikeInScope()));
        Assert.False((await interactions.UnlikeAsync(viewer.Id, root.Comment.Id, default)).IsLikedByViewer);
        Assert.Empty(await db.CommentLikes.Where(x => x.CommentId == root.Comment.Id).ToArrayAsync());
    }

    [Fact]
    public async Task AuthorDeleteRemovesIncomingLikesAndLikeDeleteRacesCannotRecreateThem()
    {
        var data = await SeedAsync();
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var comments = scope.ServiceProvider.GetRequiredService<ICommentService>();
        var interactions = scope.ServiceProvider.GetRequiredService<ICommunityInteractionService>();
        var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        var now = DateTimeOffset.UtcNow;
        var liker = new User(Guid.NewGuid(), now); liker.Activate(now);
        db.AddRange(liker, new UserProfile(Guid.NewGuid(), liker.Id, "Delete race liker", now));
        await db.SaveChangesAsync();
        var target = CommunityTargetIdentity.Story(data.CreatorSlug, data.StorySlug);
        var root = await comments.CreateRootAsync(data.AuthorId, target, new("delete with Likes"), "delete-like-root", default);
        _ = await comments.CreateReplyAsync(liker.Id, root.Comment.Id, new("structural Reply"), "delete-like-reply", default);
        var independent = await comments.CreateRootAsync(data.AuthorId, target, new("independent"), "delete-like-independent", default);
        await interactions.LikeAsync(liker.Id, root.Comment.Id, default);
        await interactions.LikeAsync(liker.Id, independent.Comment.Id, default);

        await comments.DeleteAsync(data.AuthorId, root.Comment.Id, root.Comment.EditTag!, default);
        await comments.DeleteAsync(data.AuthorId, root.Comment.Id, root.Comment.EditTag!, default);
        Assert.False(await db.CommentLikes.AnyAsync(x => x.CommentId == root.Comment.Id));
        Assert.True(await db.CommentLikes.AnyAsync(x => x.CommentId == independent.Comment.Id));
        var tombstone = (await comments.ListRootsAsync(target, liker.Id, CommentSort.Oldest, null, 20, default))
            .Items.Single(x => x.Id == root.Comment.Id);
        Assert.True(tombstone.IsTombstone);
        Assert.Equal(0, tombstone.LikeCount);
        Assert.False(tombstone.IsLikedByViewer);
        Assert.False(tombstone.CanLike);
        await Assert.ThrowsAsync<NotFoundException>(() =>
            interactions.LikeAsync(liker.Id, root.Comment.Id, default));

        async Task<Exception?> RaceLikeAsync(Guid id, bool like)
        {
            try
            {
                await using var raceScope = fixture.RequireFactory().Services.CreateAsyncScope();
                var service = raceScope.ServiceProvider.GetRequiredService<ICommunityInteractionService>();
                if (like) await service.LikeAsync(liker.Id, id, default);
                else await service.UnlikeAsync(liker.Id, id, default);
                return null;
            }
            catch (Exception exception) { return exception; }
        }
        async Task<Exception?> RaceDeleteAsync(Guid id, string tag)
        {
            try
            {
                await using var raceScope = fixture.RequireFactory().Services.CreateAsyncScope();
                await raceScope.ServiceProvider.GetRequiredService<ICommentService>()
                    .DeleteAsync(data.AuthorId, id, tag, default);
                return null;
            }
            catch (Exception exception) { return exception; }
        }

        var likeRace = await comments.CreateRootAsync(data.AuthorId, target, new("Like delete race"), "like-delete-race", default);
        var likeOutcomes = await Task.WhenAll(
            RaceLikeAsync(likeRace.Comment.Id, true),
            RaceDeleteAsync(likeRace.Comment.Id, likeRace.Comment.EditTag!));
        Assert.Null(likeOutcomes[1]);
        Assert.True(likeOutcomes[0] is null or NotFoundException);

        var unlikeRace = await comments.CreateRootAsync(data.AuthorId, target, new("Unlike delete race"), "unlike-delete-race", default);
        await interactions.LikeAsync(liker.Id, unlikeRace.Comment.Id, default);
        var unlikeOutcomes = await Task.WhenAll(
            RaceLikeAsync(unlikeRace.Comment.Id, false),
            RaceDeleteAsync(unlikeRace.Comment.Id, unlikeRace.Comment.EditTag!));
        Assert.Null(unlikeOutcomes[1]);
        Assert.True(unlikeOutcomes[0] is null or NotFoundException);

        await using var verifyScope = fixture.RequireFactory().Services.CreateAsyncScope();
        var verify = verifyScope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        Assert.False(await verify.CommentLikes.AnyAsync(x =>
            x.CommentId == likeRace.Comment.Id || x.CommentId == unlikeRace.Comment.Id));
    }

    [Fact]
    public async Task CommentReportEvidenceAndModeratorHideRestoreAreRestrictedAndReplaySafe()
    {
        var data = await SeedAsync();
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var comments = scope.ServiceProvider.GetRequiredService<ICommentService>();
        var reports = scope.ServiceProvider.GetRequiredService<IModerationReportService>();
        var actions = scope.ServiceProvider.GetRequiredService<IModerationActionService>();
        var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        var now = DateTimeOffset.UtcNow;
        var reporter = new User(Guid.NewGuid(), now); reporter.Activate(now);
        var moderator = new User(Guid.NewGuid(), now); moderator.Activate(now); moderator.SetRole(UserRole.Moderator, now);
        var otherModerator = new User(Guid.NewGuid(), now); otherModerator.Activate(now); otherModerator.SetRole(UserRole.Moderator, now);
        db.AddRange(reporter, moderator, otherModerator,
            new UserProfile(Guid.NewGuid(), reporter.Id, "Reporter", now),
            new UserProfile(Guid.NewGuid(), moderator.Id, "Moderator", now),
            new UserProfile(Guid.NewGuid(), otherModerator.Id, "Other moderator", now));
        await db.SaveChangesAsync();
        var target = CommunityTargetIdentity.Story(data.CreatorSlug, data.StorySlug);
        var root = await comments.CreateRootAsync(data.AuthorId, target,
            new("evidence plain text", true), "report-target", default);

        var submitted = await reports.SubmitCommentAsync(reporter.Id, root.Comment.Id,
            new(ModerationReason.Harassment, "review this"), default);
        var detail = await reports.GetAsync(submitted.Id, default);
        Assert.Equal(ModerationTargetType.Comment, detail.TargetType);
        Assert.Equal("evidence plain text", detail.CommentEvidence?.BodySnapshot);
        Assert.True(detail.CommentEvidence?.IsSpoiler);
        Assert.Equal(32, detail.CommentEvidence?.IntegrityHash.Length);

        var hideOperation = Guid.NewGuid();
        var hide = await actions.HideAsync(moderator.Id,
            new(ModerationTargetType.Comment, root.Comment.Id, submitted.Id,
                ModerationReason.Harassment, " confirmed ", hideOperation), default);
        var replay = await actions.HideAsync(moderator.Id,
            new(ModerationTargetType.Comment, root.Comment.Id, submitted.Id,
                ModerationReason.Harassment, "confirmed", hideOperation), default);
        Assert.Equal(hide, replay);
        await Assert.ThrowsAsync<ConflictException>(() => actions.HideAsync(otherModerator.Id,
            new(ModerationTargetType.Comment, root.Comment.Id, submitted.Id,
                ModerationReason.Harassment, "confirmed", hideOperation), default));
        await Assert.ThrowsAsync<ConflictException>(() => actions.HideAsync(moderator.Id,
            new(ModerationTargetType.Comment, root.Comment.Id, Guid.NewGuid(),
                ModerationReason.Harassment, "confirmed", hideOperation), default));
        await Assert.ThrowsAsync<ConflictException>(() => actions.HideAsync(moderator.Id,
            new(ModerationTargetType.Comment, Guid.NewGuid(), submitted.Id,
                ModerationReason.Harassment, "confirmed", hideOperation), default));
        await Assert.ThrowsAsync<ConflictException>(() => actions.HideAsync(moderator.Id,
            new(ModerationTargetType.Comment, root.Comment.Id, submitted.Id,
                ModerationReason.Privacy, "confirmed", hideOperation), default));
        await Assert.ThrowsAsync<ConflictException>(() => actions.HideAsync(moderator.Id,
            new(ModerationTargetType.Comment, root.Comment.Id, submitted.Id,
                ModerationReason.Harassment, "different note", hideOperation), default));
        await Assert.ThrowsAsync<ConflictException>(() => actions.RestoreAsync(moderator.Id,
            new(ModerationTargetType.Comment, root.Comment.Id, submitted.Id,
                ModerationReason.Harassment, "confirmed", hideOperation), default));
        Assert.Empty((await comments.ListRootsAsync(target, null, CommentSort.Oldest, null, 20, default)).Items);

        await actions.RestoreAsync(moderator.Id,
            new(ModerationTargetType.Comment, root.Comment.Id, null,
                ModerationReason.Harassment, null, Guid.NewGuid()), default);
        Assert.Single((await comments.ListRootsAsync(target, null, CommentSort.Oldest, null, 20, default)).Items);
        Assert.Equal(2, await db.ModerationAudits.CountAsync(audit =>
            audit.TargetType == ModerationTargetType.Comment &&
            audit.TargetId == root.Comment.Id &&
            (audit.Action == ModerationAuditAction.CommentHidden || audit.Action == ModerationAuditAction.CommentRestored)));
    }

    [Fact]
    public async Task ReportLikeAndModerationRacesPreserveCommittedTruthWithoutLeakage()
    {
        var data = await SeedAsync();
        await using var setup = fixture.RequireFactory().Services.CreateAsyncScope();
        var db = setup.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        var comments = setup.ServiceProvider.GetRequiredService<ICommentService>();
        var now = DateTimeOffset.UtcNow;
        var reporter = new User(Guid.NewGuid(), now); reporter.Activate(now);
        var liker = new User(Guid.NewGuid(), now); liker.Activate(now);
        var moderator = new User(Guid.NewGuid(), now); moderator.Activate(now); moderator.SetRole(UserRole.Moderator, now);
        db.AddRange(reporter, liker, moderator,
            new UserProfile(Guid.NewGuid(), reporter.Id, "Race reporter", now),
            new UserProfile(Guid.NewGuid(), liker.Id, "Race liker", now),
            new UserProfile(Guid.NewGuid(), moderator.Id, "Race moderator", now));
        await db.SaveChangesAsync();
        var target = CommunityTargetIdentity.Story(data.CreatorSlug, data.StorySlug);

        async Task<Exception?> Run(Func<IServiceProvider, Task> action)
        {
            try
            {
                await using var raceScope = fixture.RequireFactory().Services.CreateAsyncScope();
                await action(raceScope.ServiceProvider);
                return null;
            }
            catch (Exception exception) { return exception; }
        }

        var reportEdit = await comments.CreateRootAsync(data.AuthorId, target,
            new("report snapshot before"), "race-report-edit", default);
        Guid? reportId = null;
        var reportEditOutcomes = await Task.WhenAll(
            Run(async provider => reportId = (await provider.GetRequiredService<IModerationReportService>()
                .SubmitCommentAsync(reporter.Id, reportEdit.Comment.Id,
                    new(ModerationReason.Harassment, null), default)).Id),
            Run(provider => provider.GetRequiredService<ICommentService>().EditAsync(
                data.AuthorId, reportEdit.Comment.Id, new("report snapshot after"),
                reportEdit.Comment.EditTag!, default)));
        Assert.Null(reportEditOutcomes[0]);
        Assert.True(reportEditOutcomes[1] is null or ConflictException);
        var evidence = await setup.ServiceProvider.GetRequiredService<IModerationReportService>()
            .GetAsync(reportId!.Value, default);
        Assert.Contains(evidence.CommentEvidence!.BodySnapshot,
            new[] { "report snapshot before", "report snapshot after" });

        var likeHide = await comments.CreateRootAsync(data.AuthorId, target,
            new("Like Hide race"), "race-like-hide", default);
        var likeHideOutcomes = await Task.WhenAll(
            Run(provider => provider.GetRequiredService<ICommunityInteractionService>()
                .LikeAsync(liker.Id, likeHide.Comment.Id, default)),
            Run(provider => provider.GetRequiredService<IModerationActionService>().HideAsync(moderator.Id,
                new(ModerationTargetType.Comment, likeHide.Comment.Id, null,
                    ModerationReason.Other, null, Guid.NewGuid()), default)));
        Assert.Null(likeHideOutcomes[1]);
        Assert.True(likeHideOutcomes[0] is null or NotFoundException);
        Assert.DoesNotContain((await comments.ListRootsAsync(target, null, CommentSort.Oldest, null, 20, default)).Items,
            item => item.Id == likeHide.Comment.Id);

        var hideEdit = await comments.CreateRootAsync(data.AuthorId, target,
            new("Hide Edit race"), "race-hide-edit", default);
        var hideEditOutcomes = await Task.WhenAll(
            Run(provider => provider.GetRequiredService<IModerationActionService>().HideAsync(moderator.Id,
                new(ModerationTargetType.Comment, hideEdit.Comment.Id, null,
                    ModerationReason.Other, null, Guid.NewGuid()), default)),
            Run(provider => provider.GetRequiredService<ICommentService>().EditAsync(
                data.AuthorId, hideEdit.Comment.Id, new("edited during Hide"),
                hideEdit.Comment.EditTag!, default)));
        Assert.True(hideEditOutcomes[0] is null or ConflictException);
        Assert.True(hideEditOutcomes[1] is null or ConflictException or NotFoundException);
        Assert.True(hideEditOutcomes.Count(x => x is null) >= 1);

        var hideDelete = await comments.CreateRootAsync(data.AuthorId, target,
            new("Hide Delete race"), "race-hide-delete", default);
        var hideDeleteOutcomes = await Task.WhenAll(
            Run(provider => provider.GetRequiredService<IModerationActionService>().HideAsync(moderator.Id,
                new(ModerationTargetType.Comment, hideDelete.Comment.Id, null,
                    ModerationReason.Other, null, Guid.NewGuid()), default)),
            Run(provider => provider.GetRequiredService<ICommentService>().DeleteAsync(
                data.AuthorId, hideDelete.Comment.Id, hideDelete.Comment.EditTag!, default)));
        Assert.True(hideDeleteOutcomes[0] is null or ConflictException);
        Assert.True(hideDeleteOutcomes[1] is null or ConflictException or NotFoundException);
        Assert.True(hideDeleteOutcomes.Count(x => x is null) >= 1);

        var hideReply = await comments.CreateRootAsync(data.AuthorId, target,
            new("Hide Reply race"), "race-hide-reply", default);
        var hideReplyOutcomes = await Task.WhenAll(
            Run(provider => provider.GetRequiredService<IModerationActionService>().HideAsync(moderator.Id,
                new(ModerationTargetType.Comment, hideReply.Comment.Id, null,
                    ModerationReason.Other, null, Guid.NewGuid()), default)),
            Run(provider => provider.GetRequiredService<ICommentService>().CreateReplyAsync(
                reporter.Id, hideReply.Comment.Id, new("race Reply"), "race-hide-reply-child", default)));
        Assert.Null(hideReplyOutcomes[0]);
        Assert.True(hideReplyOutcomes[1] is null or NotFoundException or ConflictException);
        await Assert.ThrowsAsync<NotFoundException>(() =>
            comments.ListRepliesAsync(hideReply.Comment.Id, null, null, 20, default));

        var restoreTarget = await comments.CreateRootAsync(data.AuthorId, target,
            new("Restore target race"), "race-restore-target", default);
        await setup.ServiceProvider.GetRequiredService<IModerationActionService>().HideAsync(moderator.Id,
            new(ModerationTargetType.Comment, restoreTarget.Comment.Id, null,
                ModerationReason.Other, null, Guid.NewGuid()), default);
        var restoreOutcomes = await Task.WhenAll(
            Run(provider => provider.GetRequiredService<IModerationActionService>().RestoreAsync(moderator.Id,
                new(ModerationTargetType.Comment, restoreTarget.Comment.Id, null,
                    ModerationReason.Other, null, Guid.NewGuid()), default)),
            Run(provider => provider.GetRequiredService<NovelVerseDbContext>().Stories
                .Where(story => story.Slug == data.StorySlug)
                .ExecuteUpdateAsync(setters => setters.SetProperty(
                    story => story.ModerationVisibility, ModerationVisibility.Hidden))));
        Assert.True(restoreOutcomes[0] is null or ConflictException);
        Assert.Null(restoreOutcomes[1]);
        await Assert.ThrowsAsync<NotFoundException>(() =>
            comments.ListRootsAsync(target, null, CommentSort.Oldest, null, 20, default));
    }

    [Fact]
    public async Task PrivacyDeletionBoundarySerializesEveryActorMutationShapeWithoutResurrection()
    {
        var data = await SeedAsync();
        await using var setup = fixture.RequireFactory().Services.CreateAsyncScope();
        var db = setup.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        var comments = setup.ServiceProvider.GetRequiredService<ICommentService>();
        var interactions = setup.ServiceProvider.GetRequiredService<ICommunityInteractionService>();
        var target = CommunityTargetIdentity.Story(data.CreatorSlug, data.StorySlug);
        var authoredEdit = await comments.CreateRootAsync(data.AuthorId, target,
            new("privacy edit body"), "privacy-matrix-edit", default);
        var authoredDelete = await comments.CreateRootAsync(data.AuthorId, target,
            new("privacy delete body"), "privacy-matrix-delete", default);
        var structuralRoot = await comments.CreateRootAsync(data.AuthorId, target,
            new("privacy structural body"), "privacy-matrix-structural", default);
        var incomingReply = await comments.CreateReplyAsync(data.CreatorId, structuralRoot.Comment.Id,
            new("unrelated incoming Reply"), "privacy-matrix-incoming", default);
        var otherLiked = await comments.CreateRootAsync(data.CreatorId, target,
            new("other liked"), "privacy-matrix-other-liked", default);
        var otherToLike = await comments.CreateRootAsync(data.CreatorId, target,
            new("other to Like"), "privacy-matrix-other-to-like", default);
        var otherToReport = await comments.CreateRootAsync(data.CreatorId, target,
            new("other to report"), "privacy-matrix-other-report", default);
        await interactions.LikeAsync(data.AuthorId, otherLiked.Comment.Id, default);

        async Task<Exception?> Run(Func<IServiceProvider, Task> action)
        {
            try
            {
                await using var raceScope = fixture.RequireFactory().Services.CreateAsyncScope();
                await action(raceScope.ServiceProvider);
                return null;
            }
            catch (Exception exception) { return exception; }
        }

        var mutations = new[]
        {
            Run(provider => provider.GetRequiredService<ICommentService>().CreateRootAsync(
                data.AuthorId, target, new("racing create"), "privacy-matrix-create", default)),
            Run(provider => provider.GetRequiredService<ICommentService>().CreateReplyAsync(
                data.AuthorId, otherLiked.Comment.Id, new("racing Reply"), "privacy-matrix-reply", default)),
            Run(provider => provider.GetRequiredService<ICommentService>().EditAsync(
                data.AuthorId, authoredEdit.Comment.Id, new("racing edit"), authoredEdit.Comment.EditTag!, default)),
            Run(provider => provider.GetRequiredService<ICommentService>().DeleteAsync(
                data.AuthorId, authoredDelete.Comment.Id, authoredDelete.Comment.EditTag!, default)),
            Run(provider => provider.GetRequiredService<ICommunityInteractionService>().LikeAsync(
                data.AuthorId, otherToLike.Comment.Id, default)),
            Run(provider => provider.GetRequiredService<ICommunityInteractionService>().UnlikeAsync(
                data.AuthorId, otherLiked.Comment.Id, default)),
            Run(provider => provider.GetRequiredService<IModerationReportService>().SubmitCommentAsync(
                data.AuthorId, otherToReport.Comment.Id, new(ModerationReason.Spam, null), default)),
            Run(async provider =>
            {
                var raceDb = provider.GetRequiredService<NovelVerseDbContext>();
                await using var transaction = await raceDb.Database.BeginTransactionAsync();
                var deletedStatus = UserStatus.Deleted.ToString();
                var deletedAt = DateTimeOffset.UtcNow;
                await raceDb.Database.ExecuteSqlInterpolatedAsync(
                    $"UPDATE users SET status = {deletedStatus}, deleted_at = {deletedAt} WHERE id = {data.AuthorId}");
                await provider.GetRequiredService<ISocialPrivacyService>().UnlinkUserAsync(data.AuthorId);
                await transaction.CommitAsync();
            })
        };
        var outcomes = await Task.WhenAll(mutations);
        Assert.Null(outcomes[^1]);
        Assert.All(outcomes[..^1], outcome => Assert.True(outcome is null or UnauthorizedAccessException
            or ForbiddenException or NotFoundException or ConflictException));

        await using var verifyScope = fixture.RequireFactory().Services.CreateAsyncScope();
        var verify = verifyScope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        Assert.False(await verify.Comments.AnyAsync(x => x.AuthorUserId == data.AuthorId));
        Assert.False(await verify.Comments.AnyAsync(x => x.DeletionKind == CommentDeletionKind.Account && x.Body != null));
        Assert.False(await verify.CommentLikes.AnyAsync(x => x.UserId == data.AuthorId ||
            verify.Comments.Any(comment => comment.Id == x.CommentId && comment.DeletionKind == CommentDeletionKind.Account)));
        Assert.False(await verify.ModerationReports.AnyAsync(x => x.ReporterUserId == data.AuthorId));
        Assert.True(await verify.Comments.AnyAsync(x => x.Id == incomingReply.Comment.Id &&
            x.AuthorUserId == data.CreatorId && x.Body == "unrelated incoming Reply"));
        var retainedEvidence = await verify.CommentReportEvidence.AsNoTracking()
            .Where(x => x.CommentId == otherToReport.Comment.Id)
            .Select(x => x.BodySnapshot).SingleOrDefaultAsync();
        if (retainedEvidence is not null)
            Assert.Equal("other to report", retainedEvidence);
    }

    [Fact]
    public async Task PrivacyUnlinkRemovesCommunityIdentityBodiesAndLikesButPreservesEvidenceAndIncomingReply()
    {
        var data = await SeedAsync();
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var comments = scope.ServiceProvider.GetRequiredService<ICommentService>();
        var interactions = scope.ServiceProvider.GetRequiredService<ICommunityInteractionService>();
        var reports = scope.ServiceProvider.GetRequiredService<IModerationReportService>();
        var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        var now = DateTimeOffset.UtcNow;
        var other = new User(Guid.NewGuid(), now); other.Activate(now);
        db.AddRange(other, new UserProfile(Guid.NewGuid(), other.Id, "Other", now));
        await db.SaveChangesAsync();
        var target = CommunityTargetIdentity.Story(data.CreatorSlug, data.StorySlug);
        var root = await comments.CreateRootAsync(data.AuthorId, target, new("private body"), "privacy-root", default);
        var reply = await comments.CreateReplyAsync(other.Id, root.Comment.Id, new("preserved reply"), "privacy-reply", default);
        await interactions.LikeAsync(other.Id, root.Comment.Id, default);
        await interactions.LikeAsync(data.AuthorId, reply.Comment.Id, default);
        var report = await reports.SubmitCommentAsync(other.Id, root.Comment.Id,
            new(ModerationReason.Privacy, null), default);

        SocialPrivacyResult result;
        await using (var privacyScope = fixture.RequireFactory().Services.CreateAsyncScope())
            result = await privacyScope.ServiceProvider.GetRequiredService<ISocialPrivacyService>()
                .UnlinkUserAsync(data.AuthorId);
        Assert.Equal(1, result.OutgoingCommentLikes);
        Assert.Equal(1, result.IncomingCommentLikes);
        Assert.Equal(1, result.CommentsUnlinked);
        Assert.Equal(0, result.ReportsUnlinked);
        await using var verifyScope = fixture.RequireFactory().Services.CreateAsyncScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        Assert.Empty(await verifyDb.CommentLikes.Where(like => like.UserId == data.AuthorId || like.CommentId == root.Comment.Id).ToArrayAsync());
        var storedRoot = await verifyDb.Comments.SingleAsync(comment => comment.Id == root.Comment.Id);
        Assert.Null(storedRoot.AuthorUserId);
        Assert.Null(storedRoot.Body);
        Assert.Equal(CommentDeletionKind.Account, storedRoot.DeletionKind);
        Assert.Equal("private body", (await reports.GetAsync(report.Id, default)).CommentEvidence?.BodySnapshot);
        var projected = Assert.Single((await comments.ListRootsAsync(target, null, CommentSort.Oldest, null, 20, default)).Items);
        Assert.True(projected.IsTombstone);
        Assert.Single((await comments.ListRepliesAsync(root.Comment.Id, null, null, 20, default)).Items);
        await using var repeatedScope = fixture.RequireFactory().Services.CreateAsyncScope();
        Assert.Equal(new SocialPrivacyResult(), await repeatedScope.ServiceProvider
            .GetRequiredService<ISocialPrivacyService>().UnlinkUserAsync(data.AuthorId));
    }

    [Fact]
    public async Task PrivacyUnlinkRacingIncomingLikeCannotRecreateRelationship()
    {
        var data = await SeedAsync();
        await using var seedScope = fixture.RequireFactory().Services.CreateAsyncScope();
        var db = seedScope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        var comments = seedScope.ServiceProvider.GetRequiredService<ICommentService>();
        var now = DateTimeOffset.UtcNow;
        var liker = new User(Guid.NewGuid(), now); liker.Activate(now);
        db.AddRange(liker, new UserProfile(Guid.NewGuid(), liker.Id, "Race liker", now));
        await db.SaveChangesAsync();
        var root = await comments.CreateRootAsync(data.AuthorId,
            CommunityTargetIdentity.Story(data.CreatorSlug, data.StorySlug),
            new("privacy race"), "privacy-race-root", default);

        async Task<Exception?> LikeRaceAsync()
        {
            try
            {
                await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<ICommunityInteractionService>()
                    .LikeAsync(liker.Id, root.Comment.Id, default);
                return null;
            }
            catch (Exception exception) { return exception; }
        }
        async Task<Exception?> UnlinkRaceAsync()
        {
            try
            {
                await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<ISocialPrivacyService>()
                    .UnlinkUserAsync(data.AuthorId);
                return null;
            }
            catch (Exception exception) { return exception; }
        }

        var outcomes = await Task.WhenAll(LikeRaceAsync(), UnlinkRaceAsync());
        Assert.Null(outcomes[1]);
        Assert.True(outcomes[0] is null or NotFoundException);
        await using var verifyScope = fixture.RequireFactory().Services.CreateAsyncScope();
        var verify = verifyScope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        Assert.False(await verify.CommentLikes.AnyAsync(like => like.CommentId == root.Comment.Id));
        var stored = await verify.Comments.SingleAsync(comment => comment.Id == root.Comment.Id);
        Assert.Null(stored.AuthorUserId);
        Assert.Null(stored.Body);
        Assert.Equal(CommentDeletionKind.Account, stored.DeletionKind);
    }

    [Fact]
    public async Task PrivacyUnlinkAndModeratorHideAreDeterministicallySerializedInBothOrders()
    {
        await VerifyPrivacyModerationRaceAsync(hide: true, privacyFirst: true);
        await VerifyPrivacyModerationRaceAsync(hide: true, privacyFirst: false);
    }

    [Fact]
    public async Task PrivacyUnlinkAndModeratorRestoreAreDeterministicallySerializedInBothOrders()
    {
        await VerifyPrivacyModerationRaceAsync(hide: false, privacyFirst: true);
        await VerifyPrivacyModerationRaceAsync(hide: false, privacyFirst: false);
    }

    private async Task VerifyPrivacyModerationRaceAsync(bool hide, bool privacyFirst)
    {
        var race = await SeedPrivacyModerationRaceAsync(hide);
        var suffix = Guid.NewGuid().ToString("N");
        var privacyApplication = $"cv1-privacy-{suffix}";
        var moderationApplication = $"cv1-moderation-{suffix}";

        await using var blocker = new NpgsqlConnection(race.ConnectionString);
        await blocker.OpenAsync();
        await using var blockerTransaction = await blocker.BeginTransactionAsync();
        await using (var command = blocker.CreateCommand())
        {
            command.Transaction = blockerTransaction;
            command.CommandText = "SELECT id FROM comments WHERE id = @comment_id FOR UPDATE";
            command.Parameters.AddWithValue("comment_id", race.RootCommentId);
            Assert.Equal(race.RootCommentId, (Guid)(await command.ExecuteScalarAsync())!);
        }

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        Task<Exception?>? privacyTask = null;
        Task<Exception?>? moderationTask = null;
        var blockerReleased = false;
        try
        {
            if (privacyFirst)
            {
                privacyTask = RunPrivacyBoundaryAsync(race.AuthorId, privacyApplication, timeout.Token);
                await WaitForDatabaseLockAsync(race.ConnectionString, privacyApplication, timeout.Token);
                moderationTask = RunModerationAsync(race, hide, moderationApplication, timeout.Token);
                await WaitForDatabaseLockAsync(race.ConnectionString, moderationApplication, timeout.Token);
            }
            else
            {
                moderationTask = RunModerationAsync(race, hide, moderationApplication, timeout.Token);
                await WaitForDatabaseLockAsync(race.ConnectionString, moderationApplication, timeout.Token);
                privacyTask = RunPrivacyBoundaryAsync(race.AuthorId, privacyApplication, timeout.Token);
                await WaitForDatabaseLockAsync(race.ConnectionString, privacyApplication, timeout.Token);
            }

            await blockerTransaction.CommitAsync(timeout.Token);
            blockerReleased = true;
            var privacyOutcome = await privacyTask.WaitAsync(timeout.Token);
            var moderationOutcome = await moderationTask.WaitAsync(timeout.Token);
            Assert.Null(privacyOutcome);
            if (privacyFirst)
                Assert.IsType<ConflictException>(moderationOutcome);
            else
                Assert.Null(moderationOutcome);
        }
        finally
        {
            if (!blockerReleased)
                await blockerTransaction.RollbackAsync(CancellationToken.None);
        }

        await AssertPrivacyModerationFinalStateAsync(race, hide, privacyFirst);
    }

    private async Task<PrivacyModerationRaceData> SeedPrivacyModerationRaceAsync(bool hide)
    {
        var data = await SeedAsync();
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        var comments = scope.ServiceProvider.GetRequiredService<ICommentService>();
        var interactions = scope.ServiceProvider.GetRequiredService<ICommunityInteractionService>();
        var reports = scope.ServiceProvider.GetRequiredService<IModerationReportService>();
        var actions = scope.ServiceProvider.GetRequiredService<IModerationActionService>();
        var now = DateTimeOffset.UtcNow;
        var moderator = new User(Guid.NewGuid(), now); moderator.Activate(now); moderator.SetRole(UserRole.Moderator, now);
        var unrelated = new User(Guid.NewGuid(), now); unrelated.Activate(now);
        db.AddRange(moderator, unrelated,
            new UserProfile(Guid.NewGuid(), moderator.Id, "Race moderator", now),
            new UserProfile(Guid.NewGuid(), unrelated.Id, "Unrelated user", now));
        await db.SaveChangesAsync();

        var target = CommunityTargetIdentity.Story(data.CreatorSlug, data.StorySlug);
        var root = await comments.CreateRootAsync(data.AuthorId, target,
            new CreateCommentRequest("privacy moderation body", true), $"race-root-{Guid.NewGuid():N}", default);
        var incomingReply = await comments.CreateReplyAsync(data.CreatorId, root.Comment.Id,
            new CreateCommentRequest("approved incoming Reply"), $"race-incoming-{Guid.NewGuid():N}", default);
        await interactions.LikeAsync(data.CreatorId, root.Comment.Id, default);
        var report = await reports.SubmitCommentAsync(data.AuthorId, root.Comment.Id,
            new CreateCommentReportRequest(ModerationReason.Privacy, "restricted report"), default);

        var unrelatedRoot = await comments.CreateRootAsync(data.CreatorId, target,
            new CreateCommentRequest("unrelated body"), $"race-unrelated-{Guid.NewGuid():N}", default);
        await interactions.LikeAsync(unrelated.Id, unrelatedRoot.Comment.Id, default);
        var authoredReply = await comments.CreateReplyAsync(data.AuthorId, unrelatedRoot.Comment.Id,
            new CreateCommentRequest("authored Reply"), $"race-authored-reply-{Guid.NewGuid():N}", default);
        var alreadyDeleted = await comments.CreateRootAsync(data.AuthorId, target,
            new CreateCommentRequest("already deleted"), $"race-deleted-{Guid.NewGuid():N}", default);
        await comments.DeleteAsync(data.AuthorId, alreadyDeleted.Comment.Id, alreadyDeleted.Comment.EditTag!, default);

        var initialAuditCount = 0;
        if (!hide)
        {
            await actions.HideAsync(moderator.Id,
                new ModerationActionRequest(ModerationTargetType.Comment, root.Comment.Id, report.Id,
                    ModerationReason.Privacy, "initial Hide", Guid.NewGuid()), default);
            initialAuditCount = 2;
        }

        var evidenceHash = await db.CommentReportEvidence.AsNoTracking()
            .Where(evidence => evidence.ReportId == report.Id)
            .Select(evidence => evidence.IntegrityHash)
            .SingleAsync();
        var rootVersion = await db.Comments.AsNoTracking()
            .Where(comment => comment.Id == root.Comment.Id)
            .Select(comment => comment.Version)
            .SingleAsync();
        return new PrivacyModerationRaceData(
            db.Database.GetConnectionString()!, data.AuthorId, data.CreatorId, unrelated.Id,
            moderator.Id, root.Comment.Id, incomingReply.Comment.Id, authoredReply.Comment.Id,
            alreadyDeleted.Comment.Id, unrelatedRoot.Comment.Id, report.Id, evidenceHash,
            Guid.NewGuid(), rootVersion, initialAuditCount, target);
    }

    private async Task<Exception?> RunPrivacyBoundaryAsync(
        Guid authorId,
        string applicationName,
        CancellationToken ct)
    {
        try
        {
            await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
            SetApplicationName(db, applicationName);
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            var deletedStatus = UserStatus.Deleted.ToString();
            var deletedAt = DateTimeOffset.UtcNow;
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE users SET status = {deletedStatus}, deleted_at = {deletedAt} WHERE id = {authorId}", ct);
            await scope.ServiceProvider.GetRequiredService<ISocialPrivacyService>().UnlinkUserAsync(authorId, ct);
            await transaction.CommitAsync(ct);
            return null;
        }
        catch (Exception exception) { return exception; }
    }

    private async Task<Exception?> RunModerationAsync(
        PrivacyModerationRaceData race,
        bool hide,
        string applicationName,
        CancellationToken ct)
    {
        try
        {
            await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
            SetApplicationName(db, applicationName);
            var actions = scope.ServiceProvider.GetRequiredService<IModerationActionService>();
            var request = new ModerationActionRequest(
                ModerationTargetType.Comment,
                race.RootCommentId,
                hide ? race.ReportId : null,
                ModerationReason.Privacy,
                hide ? "race Hide" : "race Restore",
                race.OperationId);
            if (hide)
                await actions.HideAsync(race.ModeratorId, request, ct);
            else
                await actions.RestoreAsync(race.ModeratorId, request, ct);
            return null;
        }
        catch (Exception exception) { return exception; }
    }

    private async Task AssertPrivacyModerationFinalStateAsync(
        PrivacyModerationRaceData race,
        bool hide,
        bool privacyFirst)
    {
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        var root = await db.Comments.AsNoTracking().SingleAsync(comment => comment.Id == race.RootCommentId);
        Assert.Null(root.Body);
        Assert.False(root.IsSpoiler);
        Assert.Null(root.AuthorUserId);
        Assert.NotNull(root.DeletedAt);
        Assert.Equal(CommentDeletionKind.Account, root.DeletionKind);
        Assert.True(root.Version > race.InitialRootVersion);
        var moderationWon = !privacyFirst;
        var expectedVisibility = hide
            ? (moderationWon ? ModerationVisibility.Hidden : ModerationVisibility.Visible)
            : (moderationWon ? ModerationVisibility.Visible : ModerationVisibility.Hidden);
        Assert.Equal(expectedVisibility, root.ModerationVisibility);

        Assert.False(await db.CommentLikes.AnyAsync(like => like.CommentId == race.RootCommentId));
        var report = await db.ModerationReports.AsNoTracking().SingleAsync(item => item.Id == race.ReportId);
        Assert.Null(report.ReporterUserId);
        var evidence = await db.CommentReportEvidence.AsNoTracking()
            .SingleAsync(item => item.ReportId == race.ReportId && item.CommentId == race.RootCommentId);
        Assert.Equal(race.EvidenceHash, evidence.IntegrityHash);
        Assert.Equal("privacy moderation body", evidence.BodySnapshot);
        Assert.True(evidence.IsSpoiler);

        var operationAudits = await db.ModerationAudits.AsNoTracking()
            .Where(audit => audit.OperationId == race.OperationId)
            .ToArrayAsync();
        Assert.Equal(moderationWon ? 1 : 0, operationAudits.Length);
        var expectedAuditCount = race.InitialAuditCount + (moderationWon ? (hide ? 2 : 1) : 0);
        Assert.Equal(expectedAuditCount, await db.ModerationAudits.CountAsync(audit =>
            audit.TargetType == ModerationTargetType.Comment && audit.TargetId == race.RootCommentId));
        Assert.Equal(hide && moderationWon ? ModerationReportStatus.ActionTaken :
            hide ? ModerationReportStatus.Open : ModerationReportStatus.ActionTaken, report.Status);

        var incomingReply = await db.Comments.AsNoTracking().SingleAsync(comment => comment.Id == race.IncomingReplyId);
        Assert.Equal(race.CreatorId, incomingReply.AuthorUserId);
        Assert.Equal("approved incoming Reply", incomingReply.Body);
        var authoredReply = await db.Comments.AsNoTracking().SingleAsync(comment => comment.Id == race.AuthoredReplyId);
        Assert.Null(authoredReply.AuthorUserId);
        Assert.Null(authoredReply.Body);
        Assert.Equal(CommentDeletionKind.Account, authoredReply.DeletionKind);
        var alreadyDeleted = await db.Comments.AsNoTracking().SingleAsync(comment => comment.Id == race.AlreadyDeletedCommentId);
        Assert.Null(alreadyDeleted.AuthorUserId);
        Assert.Null(alreadyDeleted.Body);
        Assert.Equal(CommentDeletionKind.Account, alreadyDeleted.DeletionKind);

        var unrelated = await db.Users.AsNoTracking().SingleAsync(user => user.Id == race.UnrelatedUserId);
        Assert.Equal(UserStatus.Active, unrelated.Status);
        var unrelatedRoot = await db.Comments.AsNoTracking().SingleAsync(comment => comment.Id == race.UnrelatedCommentId);
        Assert.Equal(race.CreatorId, unrelatedRoot.AuthorUserId);
        Assert.Equal("unrelated body", unrelatedRoot.Body);
        Assert.Equal(1, await db.CommentLikes.CountAsync(like => like.CommentId == race.UnrelatedCommentId));

        Assert.True(await db.ModerationReports.AnyAsync(item => item.Id == race.ReportId));
        Assert.True(await db.CommentReportEvidence.AnyAsync(item => item.ReportId == race.ReportId));
        Assert.False(await db.CommentLikes.AnyAsync(like => like.UserId == race.AuthorId));
        Assert.False(await db.ModerationReports.AnyAsync(item => item.ReporterUserId == race.AuthorId));

        var comments = scope.ServiceProvider.GetRequiredService<ICommentService>();
        var roots = await comments.ListRootsAsync(race.Target, null, CommentSort.Oldest, null, 20, default);
        var projected = roots.Items.SingleOrDefault(item => item.Id == race.RootCommentId);
        if (expectedVisibility == ModerationVisibility.Hidden)
        {
            Assert.Null(projected);
            await Assert.ThrowsAsync<NotFoundException>(() =>
                comments.ListRepliesAsync(race.RootCommentId, null, null, 20, default));
        }
        else
        {
            Assert.NotNull(projected);
            Assert.True(projected!.IsTombstone);
            Assert.Null(projected.Body);
            Assert.Null(projected.Author);
            Assert.False(projected.IsSpoiler);
            Assert.False(projected.IsOwnedByViewer);
            Assert.False(projected.CanEdit);
            Assert.False(projected.CanDelete);
            Assert.False(projected.CanLike);
            Assert.False(projected.IsLikedByViewer);
            Assert.Equal(0, projected.LikeCount);
            Assert.Single((await comments.ListRepliesAsync(
                race.RootCommentId, null, null, 20, default)).Items);
        }
    }

    private static void SetApplicationName(NovelVerseDbContext db, string applicationName)
    {
        var builder = new NpgsqlConnectionStringBuilder(db.Database.GetConnectionString())
        {
            ApplicationName = applicationName
        };
        db.Database.SetConnectionString(builder.ConnectionString);
    }

    private static async Task WaitForDatabaseLockAsync(
        string connectionString,
        string applicationName,
        CancellationToken ct)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(ct);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT EXISTS (
                SELECT 1
                FROM pg_stat_activity
                WHERE application_name = @application_name
                  AND state = 'active'
                  AND wait_event_type = 'Lock')
            """;
        command.Parameters.AddWithValue("application_name", applicationName);
        while (!ct.IsCancellationRequested)
        {
            if ((bool)(await command.ExecuteScalarAsync(ct))!)
                return;
            await Task.Delay(20, ct);
        }
        ct.ThrowIfCancellationRequested();
    }

    private async Task<FixtureData> SeedAsync(EpisodeVisibility visibility = EpisodeVisibility.Public)
    {
        await using var scope = fixture.RequireFactory().Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NovelVerseDbContext>();
        var now = DateTimeOffset.UtcNow;
        var creator = new User(Guid.NewGuid(), now); creator.Activate(now);
        var author = new User(Guid.NewGuid(), now); author.Activate(now);
        var creatorProfile = new UserProfile(Guid.NewGuid(), creator.Id, "Community Creator", now);
        var creatorSlug = $"community-{Guid.NewGuid():N}";
        creatorProfile.UpdateCreatorProfile("Community Creator", creatorSlug, now);
        var authorProfile = new UserProfile(Guid.NewGuid(), author.Id, "Community Reader", now);
        var storySlug = $"story-{Guid.NewGuid():N}";
        var story = new NovelVerse.Domain.Entities.Story(Guid.NewGuid(), creator.Id, "Community Story", storySlug,
            null, "th", StoryVisibility.Public, ContentRating.General, null, now);
        story.Publish(now);
        var episodeSlug = $"episode-{Guid.NewGuid():N}";
        var episode = new NovelVerse.Domain.Entities.Episode(Guid.NewGuid(), story.Id, "Episode", episodeSlug,
            1, 1, visibility, null, now);
        episode.Publish(now);
        db.AddRange(creator, author, creatorProfile, authorProfile, story, episode);
        await db.SaveChangesAsync();
        return new(creator.Id, author.Id, creatorSlug, storySlug, episode.Id, episodeSlug);
    }

    private static void AssertCapabilities(
        CommentResponse comment,
        bool isOwnedByViewer,
        bool canEdit,
        bool canDelete,
        bool hasEditTag)
    {
        Assert.Equal(isOwnedByViewer, comment.IsOwnedByViewer);
        Assert.Equal(canEdit, comment.CanEdit);
        Assert.Equal(canDelete, comment.CanDelete);
        Assert.Equal(hasEditTag, comment.EditTag is not null);
    }

    private sealed record FixtureData(
        Guid CreatorId, Guid AuthorId, string CreatorSlug, string StorySlug,
        Guid EpisodeId, string EpisodeSlug);

    private sealed record PrivacyModerationRaceData(
        string ConnectionString,
        Guid AuthorId,
        Guid CreatorId,
        Guid UnrelatedUserId,
        Guid ModeratorId,
        Guid RootCommentId,
        Guid IncomingReplyId,
        Guid AuthoredReplyId,
        Guid AlreadyDeletedCommentId,
        Guid UnrelatedCommentId,
        Guid ReportId,
        byte[] EvidenceHash,
        Guid OperationId,
        int InitialRootVersion,
        int InitialAuditCount,
        CommunityTargetIdentity Target);
}
