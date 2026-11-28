module PushdownPlanTests

open Xunit
open FSharpQueryStudio.Connectors

[<Fact>]
let ``PushdownQueryPlan creates table source and assigns default alias`` () =
    let plan = PushdownQueryPlan.Create("SELECT * FROM users", [])
    Assert.Equal("SELECT * FROM users", plan.BaseSql)
    Assert.Equal("_t0", plan.BaseAlias)
    Assert.False(plan.IsDistinct)

[<Fact>]
let ``PushdownQueryPlan preserves explicit alias and parameters when specified`` () =
    let plan =
        PushdownQueryPlan.Create("SELECT * FROM orders WHERE id = @p0", [ ("@p0", box 10) ], baseAlias = "o")

    Assert.Equal("o", plan.BaseAlias)
    Assert.Single(plan.BaseParameters) |> ignore
    let cloned = plan.Clone()
    Assert.Equal("o", cloned.BaseAlias)
    Assert.Equal(plan.BaseSql, cloned.BaseSql)

[<Fact>]
let ``PushdownQueryPlan builds raw sql for Sqlite dialect`` () =
    let plan = PushdownQueryPlan.Create("SELECT * FROM customers", [])
    plan.WhereClauses.Add("_t0.active = 1")
    let raw = plan.BuildRawSql(SqlDialect.Sqlite)
    Assert.Contains("customers", raw)
    Assert.Contains("WHERE", raw)
    Assert.Contains("active = 1", raw)

[<Fact>]
let ``PushdownQueryPlan builds raw sql for SqlServer dialect with paging`` () =
    let plan = PushdownQueryPlan.Create("SELECT * FROM invoices", [])

    plan.OrderBy.Add(
        {
            ColumnName = "_t0.id"
            Direction = OrderDirection.Ascending
        }
    )

    plan.Take <- Some 10
    plan.Skip <- Some 20
    let raw = plan.BuildRawSql(SqlDialect.SqlServer)
    Assert.Contains("invoices", raw)
    Assert.Contains("OFFSET 20 ROWS FETCH NEXT 10 ROWS ONLY", raw)

[<Fact>]
let ``ExtractedTable struct wrapper wraps and returns inner value`` () =
    let wrapped = ExtractedTable<int>(42)
    Assert.Equal(42, wrapped.Value)
    let asExtracted = box wrapped :?> IExtractedTable
    Assert.Equal(box 42, asExtracted.GetInnerValue())

[<Fact>]
let ``ExtractedTable struct wrapper works with complex object reference`` () =
    let data = {| Name = "Alice"; Age = 30 |}
    let wrapped = ExtractedTable<obj>(box data)
    Assert.Equal<obj>(box data, wrapped.Value)
    let asExtracted = box wrapped :?> IExtractedTable
    Assert.Equal(box data, asExtracted.GetInnerValue())
