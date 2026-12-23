using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace FiscalDocuments.Infrastructure.Persistence;

/// <summary>Usado só pelo <c>dotnet ef</c>, que assim não precisa iniciar a API nem dos segredos dela.</summary>
internal sealed class FiscalDbContextFactory : IDesignTimeDbContextFactory<FiscalDbContext>
{
    public FiscalDbContext CreateDbContext(string[] args)
    {
        // Gerar migrações não abre conexão; "database update" exige a variável de ambiente.
        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__Database") ?? "Host=localhost;Database=fiscal";
        return new FiscalDbContext(new DbContextOptionsBuilder<FiscalDbContext>().UseNpgsql(connectionString).Options);
    }
}
