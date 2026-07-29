using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NovelVerse.Domain.Entities;
using NovelVerse.Domain.Enums;

namespace NovelVerse.Infrastructure.Configurations;

public sealed class UserConfiguration : IEntityTypeConfiguration<User>
{
    public void Configure(EntityTypeBuilder<User> b)
    {
        b.ToTable("users"); b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()");
        b.Property(x => x.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(40);
        b.Property(x => x.Role).HasColumnName("role").HasConversion<string>().HasMaxLength(20)
            .HasDefaultValue(UserRole.User);
        b.Property(x => x.ActivatedAt).HasColumnName("activated_at").HasColumnType("timestamptz");
        b.Property(x => x.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
        b.Property(x => x.UpdatedAt).HasColumnName("updated_at").HasColumnType("timestamptz");
        b.Property(x => x.DeletedAt).HasColumnName("deleted_at").HasColumnType("timestamptz");
    }
}

public sealed class UserProfileConfiguration : IEntityTypeConfiguration<UserProfile>
{
    public void Configure(EntityTypeBuilder<UserProfile> b)
    {
        b.ToTable("user_profiles"); b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()");
        b.Property(x => x.UserId).HasColumnName("user_id"); b.HasIndex(x => x.UserId).IsUnique();
        b.HasOne<User>().WithOne().HasForeignKey<UserProfile>(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        b.Property(x => x.DisplayName).HasColumnName("display_name").HasMaxLength(100).IsRequired();
        b.Property(x => x.CreatorSlug).HasColumnName("creator_slug").HasMaxLength(100);
        b.HasIndex(x => x.CreatorSlug).IsUnique().HasFilter("creator_slug IS NOT NULL");
        b.Property(x => x.Bio).HasColumnName("bio").HasMaxLength(2000);
        b.Property(x => x.AvatarMediaAssetId).HasColumnName("avatar_media_asset_id");
        b.Property(x => x.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
        b.Property(x => x.UpdatedAt).HasColumnName("updated_at").HasColumnType("timestamptz");
        b.Property(x => x.ModerationVisibility).HasColumnName("moderation_visibility").HasConversion<string>()
            .HasMaxLength(20).HasDefaultValue(ModerationVisibility.Visible);
        b.Property(x => x.ModerationUpdatedAt).HasColumnName("moderation_updated_at").HasColumnType("timestamptz");
        b.Property(x => x.ModeratedByUserId).HasColumnName("moderated_by_user_id");
        b.HasOne<User>().WithMany().HasForeignKey(x => x.ModeratedByUserId).OnDelete(DeleteBehavior.Restrict);
        b.Property(x => x.ModerationVersion).HasColumnName("moderation_version").IsConcurrencyToken();
    }
}

public sealed class SocialIdentityConfiguration : IEntityTypeConfiguration<SocialIdentity>
{
    public void Configure(EntityTypeBuilder<SocialIdentity> b)
    {
        b.ToTable("social_identities"); b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()");
        b.Property(x => x.UserId).HasColumnName("user_id"); b.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        b.Property(x => x.Provider).HasColumnName("provider").HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.ProviderSubject).HasColumnName("provider_subject").HasMaxLength(255);
        b.HasIndex(x => new { x.Provider, x.ProviderSubject }).IsUnique();
        b.Property(x => x.ProviderEmail).HasColumnName("provider_email").HasMaxLength(320);
        b.Property(x => x.EmailVerified).HasColumnName("email_verified");
        b.Property(x => x.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
        b.Property(x => x.LastLoginAt).HasColumnName("last_login_at").HasColumnType("timestamptz");
    }
}

public sealed class LegalDocumentConfiguration : IEntityTypeConfiguration<LegalDocument>
{
    internal static readonly DateTimeOffset SeedDate = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    public void Configure(EntityTypeBuilder<LegalDocument> b)
    {
        b.ToTable("legal_documents"); b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()");
        b.Property(x => x.DocumentType).HasColumnName("document_type").HasConversion<string>().HasMaxLength(50);
        b.Property(x => x.Version).HasColumnName("version").HasMaxLength(50);
        b.HasIndex(x => new { x.DocumentType, x.Version }).IsUnique();
        b.HasIndex(x => x.DocumentType).IsUnique().HasFilter("is_active = true");
        b.Property(x => x.Title).HasColumnName("title").HasMaxLength(200);
        b.Property(x => x.Content).HasColumnName("content").HasColumnType("text");
        b.Property(x => x.IsRequired).HasColumnName("is_required"); b.Property(x => x.IsActive).HasColumnName("is_active");
        b.Property(x => x.EffectiveAt).HasColumnName("effective_at").HasColumnType("timestamptz");
        b.Property(x => x.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
        b.HasData(
            Seed("10000000-0000-0000-0000-000000000001", LegalDocumentType.TermsOfService, "Development Terms of Service placeholder.", true),
            Seed("10000000-0000-0000-0000-000000000002", LegalDocumentType.PrivacyNotice, "Development Privacy Notice placeholder.", true),
            Seed("10000000-0000-0000-0000-000000000003", LegalDocumentType.CreatorGuidelines, "Development Creator Guidelines placeholder.", false),
            Seed("10000000-0000-0000-0000-000000000004", LegalDocumentType.ModerationRules, "Development Moderation Rules placeholder.", false));
    }
    private static LegalDocument Seed(string id, LegalDocumentType type, string content, bool required) =>
        new(Guid.Parse(id), type, "dev-1.0", $"Development {type}", content, required, true, SeedDate, SeedDate);
}

public sealed class UserLegalAcceptanceConfiguration : IEntityTypeConfiguration<UserLegalAcceptance>
{
    public void Configure(EntityTypeBuilder<UserLegalAcceptance> b)
    {
        b.ToTable("user_legal_acceptances"); b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()");
        b.Property(x => x.UserId).HasColumnName("user_id"); b.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        b.Property(x => x.LegalDocumentId).HasColumnName("legal_document_id"); b.HasOne<LegalDocument>().WithMany().HasForeignKey(x => x.LegalDocumentId);
        b.HasIndex(x => new { x.UserId, x.LegalDocumentId }).IsUnique();
        b.Property(x => x.DocumentVersion).HasColumnName("document_version").HasMaxLength(50);
        b.Property(x => x.AcceptedAt).HasColumnName("accepted_at").HasColumnType("timestamptz");
        b.Property(x => x.AcceptanceSource).HasColumnName("acceptance_source").HasConversion<string>().HasMaxLength(30);
    }
}

public sealed class RefreshTokenConfiguration : IEntityTypeConfiguration<RefreshToken>
{
    public void Configure(EntityTypeBuilder<RefreshToken> b)
    {
        b.ToTable("refresh_tokens"); b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id").HasDefaultValueSql("gen_random_uuid()");
        b.Property(x => x.UserId).HasColumnName("user_id"); b.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        b.Property(x => x.TokenHash).HasColumnName("token_hash").HasMaxLength(64); b.HasIndex(x => x.TokenHash).IsUnique();
        b.Property(x => x.ExpiresAt).HasColumnName("expires_at").HasColumnType("timestamptz");
        b.Property(x => x.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
        b.Property(x => x.RevokedAt).HasColumnName("revoked_at").HasColumnType("timestamptz");
        b.Property(x => x.ReplacedByTokenId).HasColumnName("replaced_by_token_id");
    }
}
