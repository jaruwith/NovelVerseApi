using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NovelVerse.Domain.Entities;

namespace NovelVerse.Infrastructure.Configurations;

public sealed class ModerationReportConfiguration : IEntityTypeConfiguration<ModerationReport>
{
    public void Configure(EntityTypeBuilder<ModerationReport> b)
    {
        b.ToTable("moderation_reports");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.ReporterUserId).HasColumnName("reporter_user_id");
        b.HasOne<User>().WithMany().HasForeignKey(x => x.ReporterUserId).OnDelete(DeleteBehavior.Restrict);
        b.Property(x => x.TargetType).HasColumnName("target_type").HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.TargetId).HasColumnName("target_id");
        b.Property(x => x.Reason).HasColumnName("reason").HasConversion<string>().HasMaxLength(40);
        b.Property(x => x.Comment).HasColumnName("comment").HasMaxLength(1000);
        b.Property(x => x.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(30);
        b.Property(x => x.AssignedModeratorUserId).HasColumnName("assigned_moderator_user_id");
        b.HasOne<User>().WithMany().HasForeignKey(x => x.AssignedModeratorUserId).OnDelete(DeleteBehavior.Restrict);
        b.Property(x => x.ResolutionNote).HasColumnName("resolution_note").HasMaxLength(2000);
        b.Property(x => x.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
        b.Property(x => x.UpdatedAt).HasColumnName("updated_at").HasColumnType("timestamptz");
        b.Property(x => x.ReviewedAt).HasColumnName("reviewed_at").HasColumnType("timestamptz");
        b.Property(x => x.ResolvedAt).HasColumnName("resolved_at").HasColumnType("timestamptz");
        b.Property(x => x.Version).HasColumnName("version").IsConcurrencyToken();
        b.HasIndex(x => new { x.TargetType, x.TargetId });
        b.HasIndex(x => new { x.ReporterUserId, x.CreatedAt });
        b.HasIndex(x => new { x.Status, x.CreatedAt });
        b.HasIndex(x => new { x.ReporterUserId, x.TargetType, x.TargetId, x.Reason })
            .IsUnique().HasFilter("\"status\" IN ('Open', 'UnderReview')");
    }
}

public sealed class ModerationAuditConfiguration : IEntityTypeConfiguration<ModerationAudit>
{
    public void Configure(EntityTypeBuilder<ModerationAudit> b)
    {
        b.ToTable("moderation_audits");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.ModeratorUserId).HasColumnName("moderator_user_id");
        b.HasOne<User>().WithMany().HasForeignKey(x => x.ModeratorUserId).OnDelete(DeleteBehavior.Restrict);
        b.Property(x => x.Action).HasColumnName("action").HasConversion<string>().HasMaxLength(40);
        b.Property(x => x.TargetType).HasColumnName("target_type").HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.TargetId).HasColumnName("target_id");
        b.Property(x => x.ReportId).HasColumnName("report_id");
        b.HasOne<ModerationReport>().WithMany().HasForeignKey(x => x.ReportId).OnDelete(DeleteBehavior.Restrict);
        b.Property(x => x.ReasonCode).HasColumnName("reason_code").HasConversion<string>().HasMaxLength(40);
        b.Property(x => x.Note).HasColumnName("note").HasMaxLength(2000);
        b.Property(x => x.PreviousState).HasColumnName("previous_state").HasMaxLength(80);
        b.Property(x => x.NewState).HasColumnName("new_state").HasMaxLength(80);
        b.Property(x => x.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
        b.Property(x => x.OperationId).HasColumnName("operation_id");
        b.HasIndex(x => new { x.TargetType, x.TargetId, x.CreatedAt });
        b.HasIndex(x => x.ReportId);
        b.HasIndex(x => x.OperationId).IsUnique();
    }
}
