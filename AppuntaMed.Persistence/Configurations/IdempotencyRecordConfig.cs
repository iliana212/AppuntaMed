using AppuntaMed.Application.Idempotency;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AppuntaMed.Persistence.Configurations
{
	public class IdempotencyRecordConfig : IEntityTypeConfiguration<IdempotencyRecord>
	{
		public void Configure(EntityTypeBuilder<IdempotencyRecord> builder)
		{
			builder.ToTable("IdempotencyRecords");
			builder.HasKey(x => x.Id);
			builder.Property(x => x.UserId).IsRequired().HasMaxLength(200);
			builder.Property(x => x.Operation).IsRequired().HasMaxLength(50);
			builder.Property(x => x.IdempotencyKey).IsRequired().HasMaxLength(IdempotencyRecord.MaxKeyLength);
			builder.Property(x => x.RequestHash).IsRequired().HasMaxLength(64);

			// The key belongs to a user and an operation: another user, or another endpoint, can use the same text.
			// It is also the last defense if two requests ever got past the lock at the same time.
			builder.HasIndex(x => new { x.UserId, x.Operation, x.IdempotencyKey }).IsUnique();

			// For the cleanup job.
			builder.HasIndex(x => x.CreatedAtUtc);
		}
	}
}
