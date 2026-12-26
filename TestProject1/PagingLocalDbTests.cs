#if NET10_0_OR_GREATER
using Biwen.EFCore.UseRowNumberForPaging;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace TestProject1;

// Set PAGING_TEST_CONNECTION to test another SQL Server instance instead of LocalDB.
// dotnet test TestProject1 -f net11.0 --filter FullyQualifiedName~PagingLocalDbTests
public class PagingLocalDbTests : IDisposable
{
    private sealed class LocalDbFactAttribute : FactAttribute
    {
        public LocalDbFactAttribute()
        {
            //if (Environment.GetEnvironmentVariable("RUN_PAGING_LOCALDB") != "1")
            //    Skip = "Set RUN_PAGING_LOCALDB=1 to run with SQL Server LocalDB.";
        }
    }

    private sealed class TempContext(DbContextOptions options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder model)
        {
            model.Entity<User>().ToTable("#Users");
            model.Entity<Hobby>().ToTable("#Hobbies");
        }
    }

    private readonly List<string> commands = [];
    private readonly TempContext db;
    private IQueryable<User> Users => db.Set<User>().AsNoTracking();
    private IQueryable<User> Page => Users.OrderByDescending(x => x.Id).Skip(1).Take(2);

    public PagingLocalDbTests(Xunit.Abstractions.ITestOutputHelper output)
    {
        var connectionString = Environment.GetEnvironmentVariable("PAGING_TEST_CONNECTION")
            ?? @"Server=(localdb)\mssqllocaldb;Database=tempdb;Integrated Security=True;TrustServerCertificate=True;Pooling=False";
        var options = new DbContextOptionsBuilder()
            .UseSqlServer(connectionString, o => o.UseRowNumberForPaging())
            .LogTo(commands.Add, new[] { RelationalEventId.CommandExecuting }).Options;
        db = new TempContext(options);
        db.Database.OpenConnection();
        var connection = db.Database.GetDbConnection();
        output.WriteLine($"Server={connection.DataSource}, version={connection.ServerVersion}, database={connection.Database}");
        db.Database.ExecuteSqlRaw("""
            CREATE TABLE #Users(Id nvarchar(10), Email nvarchar(10), CreatedDate datetime DEFAULT GETDATE());
            INSERT INTO #Users(Id,Email) VALUES ('1','A'),('2','A'),('3','B'),('4','C'),('5','D');
            CREATE TABLE #Hobbies(Id nvarchar(10),Name nvarchar(10),UserId nvarchar(10));
            INSERT INTO #Hobbies VALUES ('1','game','3'),('2','read','3');
            """);
        commands.Clear();
    }

    public void Dispose() => db.Dispose();

    private void AssertLegacyPaging(int expectedCommands = 1)
    {
        Assert.Equal(expectedCommands, commands.Count);
        foreach (var sql in commands)
        {
            Assert.DoesNotContain("OFFSET ", sql, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("FETCH NEXT", sql, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("ROW_NUMBER()", sql);
        }
    }

    [LocalDbFact]
    public void DescendingPage()
    {
        Assert.Equal(new[] { "4", "3" }, Page.Select(x => x.Id).ToArray());
        AssertLegacyPaging();
    }

    [LocalDbFact]
    public void SkipOnly()
    {
        Assert.Equal(new[] { "3", "4", "5" }, Users.OrderBy(x => x.Id).Skip(2).Select(x => x.Id).ToArray());
        AssertLegacyPaging();
    }

    [LocalDbFact]
    public void DistinctBeforePaging()
    {
        var emails = Users.Select(x => x.Email).Distinct().OrderBy(x => x).Skip(1).Take(2);
        Assert.Equal(new[] { "B", "C" }, emails.ToArray());
        AssertLegacyPaging();
    }

    [LocalDbFact]
    public void GroupBeforePaging()
    {
        var emails = Users.GroupBy(x => x.Email).OrderBy(x => x.Key).Skip(1).Take(2).Select(x => x.Key);
        Assert.Equal(new[] { "B", "C" }, emails.ToArray());
        AssertLegacyPaging();
    }

    [LocalDbFact]
    public void CountAfterPaging()
    {
        Assert.Equal(2, Page.Count());
        AssertLegacyPaging();
    }

    [LocalDbFact]
    public void SplitInclude()
    {
        var users = Page.Include(x => x.Hobbies).ToList();
        Assert.Equal(new[] { ("4", 0), ("3", 2) }, users.Select(x => (x.Id, x.Hobbies!.Count)));
        Assert.Equal(new[] { "game", "read" }, users[1].Hobbies!.OrderBy(h => h.Id).Select(h => h.Name));
        AssertLegacyPaging(2);
    }

    [LocalDbFact]
    public void CompositeOrderAcrossPages()
    {
        var ordered = Users.OrderBy(x => x.Email).ThenByDescending(x => x.Id);
        var expected = new[] { "2", "1", "3", "4", "5" };
        foreach (var skip in new[] { 0, 2, 4, 6 })
        {
            var actual = ordered.Skip(skip).Take(2).Select(x => x.Id).ToArray();
            Assert.Equal(expected.Skip(skip).Take(2), actual);
        }
        AssertLegacyPaging(4);
    }

    [LocalDbFact]
    public void FilterAfterPaging()
    {
        var ids = Page.Where(x => x.Email == "B").Select(x => x.Id).ToArray();
        Assert.Equal(new[] { "3" }, ids);
        AssertLegacyPaging();
    }

    [LocalDbFact]
    public void ComputedScalar()
    {
        Assert.Equal(new[] { "4!", "3!" }, Page.Select(x => x.Id + "!").ToArray());
        AssertLegacyPaging();
    }

    [LocalDbFact]
    public void RowNumberAliasCollision()
    {
        var rows = Page.Select(x => new { _Row_ = x.Id }).ToList();
        Assert.Equal(new[] { "4", "3" }, rows.Select(x => x._Row_));
        AssertLegacyPaging();
    }

    [LocalDbFact]
    public void LargeOffset()
    {
        Assert.Empty(Users.OrderBy(x => x.Id).Skip(int.MaxValue).Take(2).ToList());
        AssertLegacyPaging();
    }
}
#endif
