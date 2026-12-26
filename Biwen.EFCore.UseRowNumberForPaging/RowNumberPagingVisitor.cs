// Licensed to the Biwen.EFCore.UseRowNumberForPaging under one or more agreements.
// The Biwen.EFCore.UseRowNumberForPaging licenses this file to you under the MIT license. 
// See the LICENSE file in the project root for more information.
// Biwen.EFCore.UseRowNumberForPaging Author: 万雅虎, Github: https://github.com/vipwan
// Bring back support for UseRowNumberForPaging in EntityFrameworkCore 11,10/9.0/8.0 Use a ROW_NUMBER() in queries instead of OFFSET/FETCH. This method is backwards-compatible to SQL Server 2005.

#if NET10_0 || NET11_0
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Storage;

namespace Biwen.EFCore.UseRowNumberForPaging;

internal sealed class RowNumberPagingVisitor(
    RelationalQueryTranslationPostprocessorDependencies dependencies,
    SqlAliasManager aliases) : ExpressionVisitor
{
    private readonly ISqlExpressionFactory sql = dependencies.SqlExpressionFactory;
    private readonly RelationalTypeMapping bigint = dependencies.TypeMappingSource.FindMapping(typeof(long));

    protected override Expression VisitExtension(Expression node) => node switch
    {
        ShapedQueryExpression shaped when shaped.QueryExpression is SelectExpression select =>
            shaped.Update(VisitSelect(select, true), Visit(shaped.ShaperExpression)),
        // Split queries store each additional command in the shaper.
        RelationalSplitCollectionShaperExpression split => split.Update(
            split.ParentIdentifier, split.ChildIdentifier,
            VisitSelect(split.SelectExpression, true), Visit(split.InnerShaper)),
        SelectExpression select => VisitSelect(select, false),
        _ => base.VisitExtension(node)
    };

    private SelectExpression VisitSelect(SelectExpression source, bool isCommand)
    {
        // Count, joins and other operators can wrap the paged SELECT.
        var select = (SelectExpression)base.VisitExtension(source);
        if (select.Offset is null)
            return select;

        var table = aliases.GenerateTableAlias("t");
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var inner = new List<ProjectionExpression>();
        var outer = new List<ProjectionExpression>();
        foreach (var projection in select.Projection)
        {
            var expression = projection.Expression;
            var name = UniqueName(names, string.IsNullOrEmpty(projection.Alias) ? "value" : projection.Alias);
            inner.Add(new ProjectionExpression(expression, name));
            var column = new ColumnExpression(name, table, expression.Type, expression.TypeMapping,
                expression is not ColumnExpression { IsNullable: false });
            outer.Add(new ProjectionExpression(column, projection.Alias));
        }

        var rowName = UniqueName(names, "_Row_");
        var orderings = select.Orderings.Count > 0
            ? select.Orderings
            : [new OrderingExpression(new SqlFragmentExpression("(SELECT 1)"), true)];
        inner.Add(new ProjectionExpression(new RowNumberExpression([], orderings, bigint), rowName));
#pragma warning disable EF1001 // EF Core's derived table constructor is internal API.
        var numbered = new SelectExpression(table, select.Tables, select.Predicate,
            select.GroupBy, select.Having, inner, select.IsDistinct, [], null, null, null, null);
#pragma warning restore EF1001

        var row = new ColumnExpression(rowName, table, typeof(long), bigint, false);
        var offset = sql.Convert(select.Offset, typeof(long), bigint);
        var predicate = sql.GreaterThan(row, offset);
        if (select.Limit is not null)
        {
            var limit = sql.Convert(select.Limit, typeof(long), bigint);
            predicate = sql.AndAlso(predicate, sql.LessThanOrEqual(row, sql.Add(offset, limit)));
        }

        // SQL Server disallows a bare ORDER BY inside derived tables.
        return select.Update([numbered], predicate, [], null, outer,
            isCommand ? [new OrderingExpression(row, true)] : [], null, null);
    }

    private static string UniqueName(HashSet<string> names, string preferred)
    {
        var name = preferred;
        for (var i = 1; !names.Add(name); i++)
            name = preferred + i;
        return name;
    }
}
#endif
