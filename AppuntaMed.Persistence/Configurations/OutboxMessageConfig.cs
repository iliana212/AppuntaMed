using AppuntaMed.Application.Outbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AppuntaMed.Persistence.Configurations
{
	public class OutboxMessageConfig : IEntityTypeConfiguration<OutboxMessage>
	{
		public void Configure(EntityTypeBuilder<OutboxMessage> builder)
		{
			builder.ToTable("OutboxMessages");
			builder.HasKey(x => x.Id);
			builder.Property(x => x.Type).IsRequired().HasMaxLength(100);
			builder.Property(x => x.Payload).IsRequired();
			builder.Property(x => x.LastError).HasMaxLength(2000);

			// The job looks for "not processed and due": this index covers that filter.
			builder.HasIndex(x => new { x.ProcessedAtUtc, x.NextAttemptAtUtc });
		}
	}
}
