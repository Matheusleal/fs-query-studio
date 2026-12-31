module ExpressionTranslatorUnitTests

open System
open Xunit
open FSharpQueryStudio.Connectors

[<Fact>]
let ``PushdownQueryPlan formats select query correctly`` () =
    let plan = PushdownQueryPlan.Create("SELECT * FROM customers", [])
    let sql = plan.BuildRawQuery(SqlDialect.Sqlite)
    Assert.Contains("FROM", sql)
    Assert.Contains("customers", sql)

[<Fact>]
let ``PushdownQueryPlan formats select query with schema prefix in SqlServer dialect`` () =
    let plan = PushdownQueryPlan.Create("SELECT * FROM [billing].[invoices]", [])
    let sql = plan.BuildRawQuery(SqlDialect.SqlServer)
    Assert.Contains("billing", sql)
    Assert.Contains("invoices", sql)

[<Fact>]
let ``PushdownQueryPlan can build projections and where filters`` () =
    let plan = PushdownQueryPlan.Create("SELECT * FROM products", [])
    plan.Projection <- Some "_t0.id, _t0.price"
    plan.WhereClauses.Add("_t0.price > 100")
    let sql = plan.BuildRawQuery(SqlDialect.Sqlite)
    Assert.Contains("WHERE", sql)
    Assert.Contains("price > 100", sql)

[<Fact>]
let ``PushdownQueryPlan supports limit and offset clauses in Sqlite dialect`` () =
    let plan = PushdownQueryPlan.Create("SELECT * FROM logs", [])
    plan.Take <- Some 25
    plan.Skip <- Some 50
    let sql = plan.BuildRawQuery(SqlDialect.Sqlite)
    Assert.Contains("LIMIT 25 OFFSET 50", sql)
