using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace STAR.Infrastructure.Persistence;

/// <summary>
/// Design-time factory enabling `dotnet ef migrations` directly against STAR.Infrastructure
/// without launching the full API host or loading ONNX/OpenCV native models.
/// </summary>
public sealed class StarMultimediaDbContextFactory : IDesignTimeDbContextFactory<StarMultimediaDbContext>
{
    public StarMultimediaDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("STAR_SQLSERVER_CONNECTION")
            ?? "Server=localhost;Database=StarMultimediaDb;Trusted_Connection=True;TrustServerCertificate=True;MultipleActiveResultSets=True;";

        var optionsBuilder = new DbContextOptionsBuilder<StarMultimediaDbContext>();
        optionsBuilder.UseSqlServer(connectionString, sql =>
        {
            sql.MigrationsAssembly(typeof(StarMultimediaDbContext).Assembly.FullName);
            sql.EnableRetryOnFailure(maxRetryCount: 3, maxRetryDelay: TimeSpan.FromSeconds(5), errorNumbersToAdd: null);
        });

        return new StarMultimediaDbContext(optionsBuilder.Options);
    }
}
