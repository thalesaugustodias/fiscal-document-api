using System.Text;
using System.Text.Json;
using FiscalDocuments.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace FiscalDocuments.Infrastructure.Persistence;

public sealed class FiscalDbContext(DbContextOptions<FiscalDbContext> options) : DbContext(options)
{
    internal const string FiscalKeyIndex = "ux_fiscal_documents_fiscal_key";
    internal const string SummaryPrimaryKey = "pk_processing_summaries";

    // jsonb não preserva a ordem das propriedades, então o discriminador pode não ser a primeira.
    private static readonly JsonSerializerOptions DetailsJson = new(JsonSerializerDefaults.Web) { AllowOutOfOrderMetadataProperties = true };

    public DbSet<FiscalDocument> Documents => Set<FiscalDocument>();

    public DbSet<DocumentContent> Contents => Set<DocumentContent>();

    public DbSet<ProcessingSummary> Summaries => Set<ProcessingSummary>();

    public DbSet<OutboxMessage> Outbox => Set<OutboxMessage>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<FiscalDocument>(e =>
        {
            e.ToTable("fiscal_documents");
            e.HasKey(d => d.Id).HasName("pk_fiscal_documents");
            e.Property(d => d.Id).ValueGeneratedNever();
            e.Property(d => d.Type).HasConversion<string>().HasMaxLength(10);
            e.Property(d => d.Layout).HasMaxLength(40);
            e.Property(d => d.FiscalKey).HasMaxLength(50);
            e.Property(d => d.ContentHash).HasMaxLength(64).IsFixedLength();
            e.Property(d => d.IssuerCnpj).HasMaxLength(14).IsFixedLength();
            e.Property(d => d.IssuerName).HasMaxLength(300);
            e.Property(d => d.RecipientTaxIdKind).HasConversion<string>().HasMaxLength(4);
            e.Property(d => d.RecipientTaxId).HasMaxLength(14);
            e.Property(d => d.RecipientName).HasMaxLength(300);
            e.Property(d => d.Uf).HasMaxLength(2).IsFixedLength();
            e.Property(d => d.Series).HasMaxLength(300);
            e.Property(d => d.TotalAmount).HasPrecision(18, 2);
            e.Property(d => d.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(d => d.Notes).HasMaxLength(FiscalDocument.NotesMaxLength);
            e.Property(d => d.InternalReference).HasMaxLength(FiscalDocument.InternalReferenceMaxLength);
            e.Property(d => d.Version).IsConcurrencyToken();
            e.Property(d => d.Details).HasColumnType("jsonb").HasConversion(new ValueConverter<DocumentDetails, string>(
                details => JsonSerializer.Serialize(details, DetailsJson),
                json => JsonSerializer.Deserialize<DocumentDetails>(json, DetailsJson)!));
            e.HasQueryFilter(d => d.DeletedAt == null);

            // Inclui excluídos de propósito: a chave de um documento excluído continua reservada.
            e.HasIndex(d => d.FiscalKey).IsUnique().HasDatabaseName(FiscalKeyIndex);
            e.HasIndex(d => new { d.IssuedAt, d.Id }).HasDatabaseName("ix_fiscal_documents_issued_at");
            e.HasIndex(d => new { d.ReceivedAt, d.Id }).HasDatabaseName("ix_fiscal_documents_received_at");
            e.HasIndex(d => new { d.IssuerCnpj, d.IssuedAt }).HasDatabaseName("ix_fiscal_documents_issuer_cnpj");
            e.HasIndex(d => new { d.RecipientTaxId, d.IssuedAt }).HasDatabaseName("ix_fiscal_documents_recipient_tax_id");
            e.HasIndex(d => new { d.Uf, d.IssuedAt }).HasDatabaseName("ix_fiscal_documents_uf");
        });

        modelBuilder.Entity<DocumentContent>(e =>
        {
            e.ToTable("document_contents");
            e.HasKey(c => c.DocumentId).HasName("pk_document_contents");
            e.HasOne<FiscalDocument>().WithOne().HasForeignKey<DocumentContent>(c => c.DocumentId)
                .HasConstraintName("fk_document_contents_document").OnDelete(DeleteBehavior.Restrict).IsRequired();
        });

        modelBuilder.Entity<ProcessingSummary>(e =>
        {
            e.ToTable("processing_summaries");
            e.HasKey(s => s.DocumentId).HasName(SummaryPrimaryKey);
            e.Property(s => s.DocumentType).HasConversion<string>().HasMaxLength(10);
            e.Property(s => s.IssuerCnpj).HasMaxLength(14).IsFixedLength();
            e.Property(s => s.IssuerName).HasMaxLength(300);
            e.Property(s => s.TotalAmount).HasPrecision(18, 2);
            e.Property(s => s.Result).HasMaxLength(20);
            e.HasOne<FiscalDocument>().WithOne().HasForeignKey<ProcessingSummary>(s => s.DocumentId)
                .HasConstraintName("fk_processing_summaries_document").OnDelete(DeleteBehavior.Restrict).IsRequired();
        });

        modelBuilder.Entity<OutboxMessage>(e =>
        {
            e.ToTable("outbox_messages");
            e.HasKey(m => m.Id).HasName("pk_outbox_messages");
            e.Property(m => m.Id).ValueGeneratedNever();
            e.Property(m => m.Type).HasMaxLength(100);
            e.Property(m => m.RoutingKey).HasMaxLength(100);
            e.Property(m => m.CorrelationId).HasMaxLength(64);
            e.Property(m => m.Payload).HasColumnType("jsonb");
            e.Property(m => m.LastError).HasMaxLength(200);
            e.HasIndex(m => m.NextAttemptAt).HasDatabaseName("ix_outbox_messages_pending").HasFilter("published_at IS NULL");
        });

        foreach (var property in modelBuilder.Model.GetEntityTypes().SelectMany(t => t.GetProperties()))
        {
            property.SetColumnName(ToSnakeCase(property.Name));
        }
    }

    private static string ToSnakeCase(string name)
    {
        var builder = new StringBuilder(name.Length + 8);
        foreach (var c in name)
        {
            if (char.IsUpper(c) && builder.Length > 0)
            {
                builder.Append('_');
            }

            builder.Append(char.ToLowerInvariant(c));
        }

        return builder.ToString();
    }
}
