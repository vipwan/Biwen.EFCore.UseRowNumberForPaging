#if NET10_0 || NET11_0
using Microsoft.EntityFrameworkCore;

namespace TestProject1;

public class PagingSqlTests
{
    [Fact]
    public void OrderedPageUsesBigintAndOrdersFinalResult()
    {
        using var db = new MyDbContext();
        var sql = db.Users.OrderByDescending(x => x.Email).ThenBy(x => x.Id)
            .Skip(int.MaxValue).Take(2).ToQueryString();

        Assert.Contains("ROW_NUMBER() OVER(ORDER BY", sql);
        Assert.Contains("[Email] DESC", sql);
        Assert.Contains(" AS bigint)", sql);
        Assert.Matches(@"(?m)^ORDER BY \[\w+\]\.\[_Row_\];?\s*$", sql);
    }

    [Fact]
    public void NestedPageIsRewrittenBeforeFiltering()
    {
        using var db = new MyDbContext();
        var sql = db.Users.OrderBy(x => x.Id).Skip(1).Take(2)
            .Where(x => x.Email != null).ToQueryString();

        Assert.Contains("ROW_NUMBER()", sql);
        Assert.DoesNotContain("OFFSET ", sql);
        Assert.DoesNotContain("FETCH NEXT", sql);
    }

    [Fact]
    public void ComputedScalarHasColumnName()
    {
        using var db = new MyDbContext();
        var sql = db.Users.OrderBy(x => x.Id).Skip(1).Select(x => x.Id + "!").ToQueryString();

        Assert.DoesNotContain("[]", sql);
        Assert.Contains("AS [value]", sql);
    }

    [Fact]
    public void RowNumberNameAvoidsCaseInsensitiveCollision()
    {
        using var db = new MyDbContext();
        var sql = db.Users.OrderBy(x => x.Id).Skip(1).Select(x => new { _row_ = x.Id }).ToQueryString();

        Assert.Contains("AS [_row_]", sql);
        Assert.Contains("AS [_Row_1]", sql);
    }
}
#endif
