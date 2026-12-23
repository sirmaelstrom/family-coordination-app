using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using FamilyCoordinationApp.Data.Entities;

namespace FamilyCoordinationApp.Data.Configurations;

public class ChoreConfiguration : IEntityTypeConfiguration<Chore>
{
    public void Configure(EntityTypeBuilder<Chore> builder)
    {
        builder.ToTable("Chores");

        // Composite PK (HouseholdId first by convention)
        builder.HasKey(c => new { c.HouseholdId, c.ChoreId });
        builder.Property(c => c.ChoreId).ValueGeneratedOnAdd();

        builder.Property(c => c.Name)
            .IsRequired()
            .HasMaxLength(FieldLengths.Chore.Name);

        builder.Property(c => c.Description)
            .HasMaxLength(FieldLengths.Chore.Description);

        // Optional emoji/short-code icon (parity with Room.Icon, ~line 21). Non-null;
        // existing rows backfill to "" via the additive migration's default.
        builder.Property(c => c.Icon)
            .IsRequired()
            .HasMaxLength(FieldLengths.Chore.Icon);

        // Enums stored as strings (codebase convention).
        builder.Property(c => c.RecurrenceMode)
            .IsRequired()
            .HasConversion<string>()
            .HasMaxLength(FieldLengths.Chore.RecurrenceMode);

        // Stored without spaces: all seven names are then 56 characters. "Sunday, Monday, …" is 62, which this
        // column refuses, so a chore for every day could not be saved. Rows written with spaces still read.
        builder.Property(c => c.DaysOfWeek)
            .HasConversion(new ValueConverter<ChoreDaysOfWeek, string>(
                days => days.ToString().Replace(" ", ""),
                text => Enum.Parse<ChoreDaysOfWeek>(text)))
            .HasMaxLength(FieldLengths.Chore.DaysOfWeek);

        builder.Property(c => c.EffortTier)
            .IsRequired()
            .HasConversion<string>()
            .HasMaxLength(FieldLengths.Chore.EffortTier);

        builder.Property(c => c.EffortPoints)
            .IsRequired()
            .HasDefaultValue(1);

        // Multi-person fields (WP-01).
        builder.Property(c => c.RequiredCount)
            .IsRequired()
            .HasDefaultValue(1);

        // LastContributionAt: nullable timestamptz — no special config needed (Npgsql convention).

        builder.Property(c => c.Status)
            .IsRequired()
            .HasConversion<string>()
            .HasMaxLength(FieldLengths.Chore.Status);

        builder.Property(c => c.AssignmentKind)
            .IsRequired()
            .HasConversion<string>()
            .HasMaxLength(FieldLengths.Chore.AssignmentKind)
            .HasDefaultValue(AssignmentKind.None);

        builder.Property(c => c.PhotoPath)
            .HasMaxLength(FieldLengths.Chore.PhotoPath);

        builder.Property(c => c.CreatedAt)
            .IsRequired();

        // Relationship to Household
        builder.HasOne(c => c.Household)
            .WithMany()
            .HasForeignKey(c => c.HouseholdId)
            .OnDelete(DeleteBehavior.Cascade);

        // Room membership is the M:N ChoreRoom join (Phase 13) — see ChoreRoomConfiguration. The old
        // single Chore→Room composite FK was removed in WP-08 (the RoomId column is dropped).

        // User FKs => Restrict (NOT Cascade): a user delete must not cascade-wipe chore history
        // (council M4). The HouseholdId cascade FK already covers household teardown.
        builder.HasOne(c => c.EnteredBy)
            .WithMany()
            .HasForeignKey(c => c.EnteredByUserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(c => c.Owner)
            .WithMany()
            .HasForeignKey(c => c.OwnerUserId)
            .OnDelete(DeleteBehavior.Restrict)
            .IsRequired(false);

        builder.HasOne(c => c.Assignee)
            .WithMany()
            .HasForeignKey(c => c.AssigneeUserId)
            .OnDelete(DeleteBehavior.Restrict)
            .IsRequired(false);

        // Concurrency token (PostgreSQL xmin) — council M7.
        builder.Property(c => c.Version)
            .IsRowVersion();
    }
}
