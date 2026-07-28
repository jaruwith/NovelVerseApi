using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using NovelVerse.Application.Common.Exceptions;
using NovelVerse.Application.Features.Engagement;
using NovelVerse.Domain.Entities;
using NovelVerse.Domain.Enums;
using NovelVerse.Infrastructure.Authentication;

namespace NovelVerse.Infrastructure.Persistence;

public sealed class EngagementService(NovelVerseDbContext db, IOptions<JwtOptions> jwtOptions, TimeProvider timeProvider) : IEngagementService
{
    private const int Heartbeat = 30, Timeout = 120, MaxDelta = 35;
    private static DateOnly UtcDate(DateTimeOffset value) => DateOnly.FromDateTime(value.UtcDateTime);
    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();
    private string ViewerDigest(string token)
    {
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(jwtOptions.Value.SigningKey + ":engagement-viewer-v1"));
        return Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();
    }
    private static string RequestHash<T>(T value) => Hash(JsonSerializer.Serialize(value));
    private (EngagementViewerKind Kind, Guid? UserId, string? Digest) Identity(EngagementViewer viewer)
    {
        if (viewer.UserId is { } userId) return (EngagementViewerKind.Authenticated, userId, null);
        if (string.IsNullOrWhiteSpace(viewer.AnonymousToken)) throw new ValidationException("Anonymous viewer credential is required.");
        return (EngagementViewerKind.Anonymous, null, ViewerDigest(viewer.AnonymousToken));
    }
    private static IQueryable<EngagementSession> Owned(IQueryable<EngagementSession> q,
        EngagementViewerKind kind, Guid? userId, string? digest) =>
        q.Where(x => x.ViewerKind == kind && x.UserId == userId && x.AnonymousViewerDigest == digest);

    public async Task<EngagementSessionResponse> StartAsync(EngagementViewer viewer, StartEngagementSessionRequest request, CancellationToken ct)
    {
        ValidateKey(request.ClientSessionKey, nameof(request.ClientSessionKey)); ValidateKey(request.IdempotencyKey, nameof(request.IdempotencyKey));
        var identity = Identity(viewer); var hash = RequestHash(request); var now = timeProvider.GetUtcNow();
        var replay = await Owned(db.EngagementSessions, identity.Kind, identity.UserId, identity.Digest)
            .SingleOrDefaultAsync(x => x.StartIdempotencyKey == request.IdempotencyKey, ct);
        if (replay is not null)
        {
            if (replay.StartRequestHash != hash) throw new ConflictException("The idempotency key was already used with a different request.");
            return Response(replay);
        }

        var target = await ResolveTarget(request.TargetType, request.TargetId, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var idempotencyLockKey = $"engagement-start:{identity.Kind}:{identity.UserId}:{identity.Digest}:{request.IdempotencyKey}";
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({idempotencyLockKey}, 0))", ct);
        var targetLockKey = $"engagement-target:{identity.Kind}:{identity.UserId}:{identity.Digest}:{request.TargetType}:{target.StoryId}:{target.EpisodeId}";
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({targetLockKey}, 0))", ct);
        var concurrentReplay = await Owned(db.EngagementSessions, identity.Kind, identity.UserId, identity.Digest)
            .SingleOrDefaultAsync(x => x.StartIdempotencyKey == request.IdempotencyKey, ct);
        if (concurrentReplay is not null)
        {
            if (concurrentReplay.StartRequestHash != hash) throw new ConflictException("The idempotency key was already used with a different request.");
            await tx.CommitAsync(ct);
            return Response(concurrentReplay);
        }
        var recent = await Owned(db.EngagementSessions.AsNoTracking(), identity.Kind, identity.UserId, identity.Digest)
            .AnyAsync(x => x.TargetType == request.TargetType && x.StoryId == target.StoryId &&
                x.EpisodeId == target.EpisodeId && x.StartedAt > now.AddMinutes(-30), ct);
        var counted = !recent;
        var session = new EngagementSession(Guid.NewGuid(), request.TargetType, target.StoryId, target.EpisodeId,
            target.StoryType, target.Revision, identity.Kind, identity.UserId, identity.Digest,
            request.ClientSessionKey, request.IdempotencyKey, hash, now, counted);
        db.EngagementSessions.Add(session);
        var date = UtcDate(now);
        var unique = !await db.EngagementDailyViewers.AsNoTracking()
            .AnyAsync(x => x.ViewerKind == identity.Kind && x.UserId == identity.UserId &&
                x.AnonymousViewerDigest == identity.Digest && x.Date == date &&
                x.TargetType == request.TargetType && x.StoryId == target.StoryId &&
                x.EpisodeId == target.EpisodeId, ct);
        if (unique) db.EngagementDailyViewers.Add(new(Guid.NewGuid(), date, request.TargetType, target.StoryId,
            target.EpisodeId, identity.Kind, identity.UserId, identity.Digest, now));
        var storyDaily = await db.StoryEngagementDaily.FindAsync([date, target.StoryId], ct)
            ?? new StoryEngagementDaily(date, target.StoryId, now);
        if (db.Entry(storyDaily).State == EntityState.Detached) db.StoryEngagementDaily.Add(storyDaily);
        storyDaily.Start(request.TargetType == EngagementTargetType.Story, counted, unique, now);
        if (target.EpisodeId is { } episodeId)
        {
            var episodeDaily = await db.EpisodeEngagementDaily.FindAsync([date, episodeId], ct)
                ?? new EpisodeEngagementDaily(date, episodeId, target.StoryId, now);
            if(db.Entry(episodeDaily).State==EntityState.Detached) db.EpisodeEngagementDaily.Add(episodeDaily);
            episodeDaily.Start(unique, now);
        }
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); return Response(session);
    }

    public async Task<EngagementActivityResponse> ActivityAsync(EngagementViewer viewer, Guid sessionId, EngagementActivityRequest request, CancellationToken ct)
    {
        ValidateKey(request.IdempotencyKey, nameof(request.IdempotencyKey));
        if(request.Sequence < 1 || request.ReportedActiveSeconds < 0 || request.ReportedActiveSeconds > MaxDelta ||
           request.ProgressPercent < 0 || request.ProgressPercent > 100) throw new ValidationException("Activity evidence is outside accepted bounds.");
        var identity=Identity(viewer);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({sessionId.ToString()}, 0))", ct);
        var session=await Owned(db.EngagementSessions,identity.Kind,identity.UserId,identity.Digest)
            .SingleOrDefaultAsync(x=>x.Id==sessionId,ct) ?? throw new NotFoundException("Engagement session was not found.");
        if(session.ClientSessionKey != request.ClientSessionKey) throw new NotFoundException("Engagement session was not found.");
        var aggregateLockKey = $"engagement-aggregate:{session.StoryId}:{session.EpisodeId}";
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({aggregateLockKey}, 0))", ct);
        await EnsureAccessible(session,ct); var now=timeProvider.GetUtcNow();
        if(session.EndedAt.HasValue || now-session.LastActivityAt>TimeSpan.FromMinutes(2)) throw new ConflictException("The engagement session has expired.");
        var hash=RequestHash(request); var existing=await db.EngagementActivityFacts.AsNoTracking().SingleOrDefaultAsync(x=>x.SessionId==sessionId&&x.IdempotencyKey==request.IdempotencyKey,ct);
        if(existing is not null)
        { if(existing.CanonicalRequestHash!=hash) throw new ConflictException("The idempotency key was already used with a different request.");
          await tx.CommitAsync(ct); return new(session.Id,existing.AcceptedActiveSeconds,session.HighestAcceptedProgress,session.QualifiedAt.HasValue,session.CompletedAt.HasValue,EngagementSuppressionReason.Duplicate); }
        if(await db.EngagementActivityFacts.AnyAsync(x=>x.SessionId==sessionId&&x.Sequence==request.Sequence,ct)) throw new ConflictException("The activity sequence was already used.");
        var newer=session.EpisodeId.HasValue && await Owned(db.EngagementSessions.AsNoTracking(),identity.Kind,identity.UserId,identity.Digest)
            .AnyAsync(x=>x.EpisodeId==session.EpisodeId&&x.Id!=session.Id&&x.StartedAt>session.StartedAt&&x.LastActivityAt>now.AddMinutes(-2),ct);
        var serverAllowance = Math.Max(0, (int)Math.Floor((now - session.LastActivityAt).TotalSeconds) + 5);
        var accepted=newer?0:Math.Min(request.ReportedActiveSeconds,Math.Min(MaxDelta,serverAllowance));
        var progress=Math.Max(session.HighestAcceptedProgress,request.ProgressPercent);
        var evidence=await ValidateEvidence(session,request,ct);
        var qualifies=!session.QualifiedAt.HasValue&&session.TargetType==EngagementTargetType.Episode&&
            session.StoryType!=StoryType.Video&&session.AcceptedActiveSeconds+accepted>=30&&evidence.ValidProgress;
        if(session.StoryType==StoryType.Comic) qualifies=!session.QualifiedAt.HasValue&&session.AcceptedActiveSeconds+accepted>=30&&evidence.ValidProgress;
        var completes=!session.CompletedAt.HasValue&&evidence.Completes&&
            (session.StoryType==StoryType.Novel?session.AcceptedActiveSeconds+accepted>=30:
             session.StoryType==StoryType.Comic?session.AcceptedActiveSeconds+accepted>=20:evidence.VideoCompletes);
        session.Accept(accepted,progress,qualifies,completes,now);
        db.EngagementActivityFacts.Add(new(Guid.NewGuid(),session.Id,request.Sequence,request.IdempotencyKey,hash,
            request.EvidenceType,accepted,progress,qualifies,completes,now));
        var date=UtcDate(now); var storyDaily=await db.StoryEngagementDaily.FindAsync([date,session.StoryId],ct)??new(date,session.StoryId,now);
        if(db.Entry(storyDaily).State==EntityState.Detached)db.StoryEngagementDaily.Add(storyDaily); storyDaily.Activity(accepted,qualifies,completes,now);
        if(session.EpisodeId is { } eid){var ep=await db.EpisodeEngagementDaily.FindAsync([date,eid],ct)??new(date,eid,session.StoryId,now);if(db.Entry(ep).State==EntityState.Detached)db.EpisodeEngagementDaily.Add(ep);ep.Activity(accepted,qualifies,completes,now);}
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new(session.Id,accepted,session.HighestAcceptedProgress,session.QualifiedAt.HasValue,session.CompletedAt.HasValue,newer?EngagementSuppressionReason.StaleTab:EngagementSuppressionReason.None);
    }

    public async Task EndAsync(EngagementViewer viewer, Guid sessionId, CancellationToken ct)
    { var i=Identity(viewer);var s=await Owned(db.EngagementSessions,i.Kind,i.UserId,i.Digest).SingleOrDefaultAsync(x=>x.Id==sessionId,ct)??throw new NotFoundException("Engagement session was not found.");s.End(timeProvider.GetUtcNow());await db.SaveChangesAsync(ct); }
    private async Task<(Guid StoryId,Guid? EpisodeId,StoryType StoryType,string Revision)> ResolveTarget(EngagementTargetType type,Guid id,CancellationToken ct)
    {
        if(type==EngagementTargetType.Story){var s=await db.Stories.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==id&&x.Status==StoryStatus.Published&&x.Visibility==StoryVisibility.Public&&x.DeletedAt==null&&x.ModerationVisibility==ModerationVisibility.Visible,ct)??throw new NotFoundException("Content was not found.");return(s.Id,null,s.StoryType,Hash($"{s.Id:N}|{s.UpdatedAt:O}|{s.Title}|{s.CoverMediaAssetId}"));}
        var e=await db.Episodes.AsNoTracking().Include(x=>x.Story).Include(x=>x.ContentBlocks).Include(x=>x.ComicPages).Include(x=>x.VideoContent).SingleOrDefaultAsync(x=>x.Id==id&&x.Status==EpisodeStatus.Published&&x.Visibility==EpisodeVisibility.Public&&x.DeletedAt==null&&x.ModerationVisibility==ModerationVisibility.Visible&&x.Story.Status==StoryStatus.Published&&x.Story.Visibility==StoryVisibility.Public&&x.Story.DeletedAt==null&&x.Story.ModerationVisibility==ModerationVisibility.Visible,ct)??throw new NotFoundException("Content was not found.");
        var parts=e.ContentBlocks.OrderBy(x=>x.SortOrder).Select(x=>$"{x.Id:N}:{x.UpdatedAt:O}").Concat(e.ComicPages.OrderBy(x=>x.SortOrder).Select(x=>$"{x.Id:N}:{x.UpdatedAt:O}"));
        return(e.StoryId,e.Id,e.Story.StoryType,Hash($"{e.Id:N}|{e.UpdatedAt:O}|{string.Join('|',parts)}|{e.VideoContent?.UpdatedAt:O}"));
    }
    private async Task EnsureAccessible(EngagementSession s,CancellationToken ct)=>_ = await ResolveTarget(s.TargetType,s.TargetType==EngagementTargetType.Story?s.StoryId:s.EpisodeId!.Value,ct);
    private async Task<(bool ValidProgress,bool Completes,bool VideoCompletes)> ValidateEvidence(EngagementSession s,EngagementActivityRequest r,CancellationToken ct)
    {
        if(s.TargetType==EngagementTargetType.Story)return(false,false,false);
        if(s.StoryType==StoryType.Novel){var ids=await db.EpisodeContentBlocks.Where(x=>x.EpisodeId==s.EpisodeId).OrderBy(x=>x.SortOrder).Select(x=>x.Id).ToListAsync(ct);var index=r.ReachedContentId.HasValue?ids.IndexOf(r.ReachedContentId.Value):-1;var valid=index>=0&&r.ReachedPosition==index+1&&r.TotalItems==ids.Count;return(valid&&r.ProgressPercent>=1,valid&&r.FinalContentReached&&index==ids.Count-1&&r.ProgressPercent>=95,false);}
        if(s.StoryType==StoryType.Comic){var ids=await db.ComicPages.Where(x=>x.EpisodeId==s.EpisodeId).OrderBy(x=>x.SortOrder).Select(x=>x.Id).ToListAsync(ct);var index=r.ReachedContentId.HasValue?ids.IndexOf(r.ReachedContentId.Value):-1;var valid=index>=0&&r.ReachedPosition==index+1&&r.TotalItems==ids.Count;return(valid&&r.ProgressPercent>=1,valid&&r.FinalContentReached&&index==ids.Count-1&&r.ProgressPercent>=95,false);}
        // The current youtube-nocookie iframe has no trusted server-verifiable Player API attestation.
        // Client playback fields are retained in the additive contract but cannot qualify/complete yet.
        return(false,false,false);
    }
    private static EngagementSessionResponse Response(EngagementSession s)=>new(s.Id,s.TargetType,s.StartedAt,Heartbeat,Timeout,s.CountedView,s.QualifiedAt.HasValue,s.CompletedAt.HasValue);
    private static void ValidateKey(string key,string field){if(string.IsNullOrWhiteSpace(key)||key.Length>100)throw new ValidationException($"{field} is required and must not exceed 100 characters.");}
}
