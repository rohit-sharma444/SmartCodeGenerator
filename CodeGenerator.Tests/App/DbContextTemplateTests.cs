using AppScaffolding;

namespace CodeGenerator.Tests.App;

[TestClass]
public class DbContextTemplateTests
{
    private static string Sample() =>
        DbContextTemplate.Source("Shop", new[] { "Customer", "Order" }, "SHOP_DB");

    [TestMethod]
    public void Source_EmitsContextWithModelsUsingAndSqlite()
    {
        var source = Sample();

        StringAssert.Contains(source, "namespace Shop.Data");
        StringAssert.Contains(source, "using Shop.Models;");
        StringAssert.Contains(source, "using Microsoft.EntityFrameworkCore;");
        StringAssert.Contains(source, "class AppDbContext : DbContext");
        StringAssert.Contains(source, "optionsBuilder.UseSqlite(ConnectionString())");
    }

    [TestMethod]
    public void Source_EmitsOneDbSetPerEntity()
    {
        var source = Sample();

        StringAssert.Contains(source, "public DbSet<Customer> Customer => Set<Customer>();");
        StringAssert.Contains(source, "public DbSet<Order> Order => Set<Order>();");
    }

    [TestMethod]
    public void Source_KeepsKeysClientAssignedAndMapsScalarsOnly()
    {
        var source = Sample();

        StringAssert.Contains(source, "Property(\"Id\").ValueGeneratedNever();");
        StringAssert.Contains(source, "if (!IsScalar(prop.PropertyType))");
        StringAssert.Contains(source, "entity.Ignore(prop.Name);");
    }

    [TestMethod]
    public void Source_CreatesTheDatabaseAndHonorsTheEnvOverride()
    {
        var source = Sample();

        StringAssert.Contains(source, "base.Database.EnsureCreated();");
        StringAssert.Contains(source, "Environment.GetEnvironmentVariable(\"SHOP_DB\")");
        StringAssert.Contains(source, "\"Data Source=\" + Path.Combine(AppContext.BaseDirectory, \"Shop.db\")");
    }
    /// <summary>
    /// An entity Database (an IT-asset app, or a SQL table called Database) made a DbSet property
    /// named Database, which hides DbContext.Database: "Database.EnsureCreated();" then bound to the
    /// DbSet and the app did not compile (CS1061). Model and ChangeTracker hide the same way.
    /// </summary>
    [TestMethod]
    public void An_entity_named_like_a_DbContext_member_does_not_hide_it()
    {
        var source = DbContextTemplate.Source("Shop", ["Database", "Model", "Customer"], "SHOP_DB");

        StringAssert.Contains(source, "base.Database.EnsureCreated();");
        StringAssert.Contains(source, "public new DbSet<Database> Database => Set<Database>();");
        StringAssert.Contains(source, "public new DbSet<Model> Model => Set<Model>();");
        StringAssert.Contains(source, "public DbSet<Customer> Customer => Set<Customer>();");
    }
}
