using FinancialApp.Domain.Privacy;
using FinancialApp.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FinancialApp.Infrastructure.Persistence.Configurations;

internal sealed class ConsentRecordConfiguration : IEntityTypeConfiguration<ConsentRecord>
{
    public void Configure(EntityTypeBuilder<ConsentRecord> builder)
    {
        builder.ToTable("consent_records", Schemas.Identity, t =>
            t.HasCheckConstraint("ck_consent_records_document_type", "document_type IN ('TermsOfUse','PrivacyPolicy')"));
        builder.HasKey(x => x.Id);
        builder.Property(x => x.DocumentType).HasMaxLength(30);
        builder.Property(x => x.DocumentVersion).HasMaxLength(ConsentRecord.VersionMaxLength);
        builder.Property(x => x.IpAddress).HasMaxLength(45);
        builder.Property(x => x.UserAgent).HasMaxLength(300);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(x => new { x.UserId, x.DocumentType, x.AcceptedAt }).IsDescending(false, false, true);
    }
}
