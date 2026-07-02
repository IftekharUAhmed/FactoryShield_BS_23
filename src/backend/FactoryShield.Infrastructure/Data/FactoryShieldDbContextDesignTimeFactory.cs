using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace FactoryShield.Infrastructure.Data;

/// <summary>
/// Design-time factory used by <c>dotnet ef</c> to instantiate
/// <see cref="FactoryShieldDbContext"/> without booting the full ASP.NET
/// host. Avoids the Swagger/Swashbuckle design-time startup failure that
/// happens when EF tools try to spin up <c>Program.cs</c>.
/// </summary>
public sealed class FactoryShieldDbContextDesignTimeFactory : IDesignTimeDbContextFactory<FactoryShieldDbContext>
{
    public FactoryShieldDbContext CreateDbContext(string[] args)
    {
        // Use the same development connection string as appsettings.json.
        // This factory only runs at design time (for `dotnet ef`), so it
        // does NOT need to read configuration files at runtime.
        const string connectionString =
            "Host=localhost;Port=5432;Database=factoryshield_dev;Username=postgres;Password=factoryshield_dev";

        var optionsBuilder = new DbContextOptionsBuilder<FactoryShieldDbContext>();
        optionsBuilder.UseNpgsql(connectionString);

        return new FactoryShieldDbContext(optionsBuilder.Options);
    }
}