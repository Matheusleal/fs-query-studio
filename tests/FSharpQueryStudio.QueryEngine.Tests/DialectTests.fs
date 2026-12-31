module DialectTests

open Xunit
open FSharpQueryStudio.Protocol
open FSharpQueryStudio.Connectors

[<Fact>]
let ``fromConnectorKind maps all known connector kinds to expected dialects`` () =
    Assert.Equal(SqlDialect.PostgreSql, SqlDialect.fromConnectorKind (ConnectorKind("PostgreSql")))
    Assert.Equal(SqlDialect.SqlServer, SqlDialect.fromConnectorKind (ConnectorKind("SqlServer")))
    Assert.Equal(SqlDialect.MySql, SqlDialect.fromConnectorKind (ConnectorKind("MySql")))
    Assert.Equal(SqlDialect.MariaDb, SqlDialect.fromConnectorKind (ConnectorKind("MariaDb")))
    Assert.Equal(SqlDialect.Oracle, SqlDialect.fromConnectorKind (ConnectorKind("Oracle")))
    Assert.Equal(SqlDialect.Sqlite, SqlDialect.fromConnectorKind (ConnectorKind("Sqlite")))

[<Fact>]
let ``fromConnectorKind defaults unknown connector kinds to Sqlite dialect`` () =
    Assert.Equal(SqlDialect.Sqlite, SqlDialect.fromConnectorKind (ConnectorKind("CustomCsv")))
    Assert.Equal(SqlDialect.Sqlite, SqlDialect.fromConnectorKind (ConnectorKind("RestApi")))

[<Fact>]
let ``quoteIdentifier formats reserved keywords and special characters correctly`` () =
    let sqlite = SqlDialect.Sqlite
    Assert.Equal("\"select\"", SqlDialect.quoteIdentifier sqlite "select")
    Assert.Equal("\"table name\"", SqlDialect.quoteIdentifier sqlite "table name")
    Assert.Equal("users", SqlDialect.quoteIdentifier sqlite "users")

[<Fact>]
let ``quoteIdentifier formats reserved words across distinct dialects`` () =
    let pg = SqlDialect.PostgreSql
    let mssql = SqlDialect.SqlServer
    let oracle = SqlDialect.Oracle
    Assert.Equal("\"from\"", SqlDialect.quoteIdentifier pg "from")
    Assert.Equal("[order]", SqlDialect.quoteIdentifier mssql "order")
    Assert.Equal("\"GROUP\"", SqlDialect.quoteIdentifier oracle "GROUP")

[<Fact>]
let ``FormatLimitOffset produces dialect-accurate pagination clauses for Sqlite and Postgres`` () =
    let sqlite = SqlDialect.Sqlite.Dialect
    let pg = SqlDialect.PostgreSql.Dialect
    Assert.Equal(" LIMIT 10 OFFSET 5", sqlite.FormatLimitOffset(Some 10, Some 5, true))
    Assert.Equal(" LIMIT 10 OFFSET 5", pg.FormatLimitOffset(Some 10, Some 5, true))
    Assert.Equal(" LIMIT 5", sqlite.FormatLimitOffset(Some 5, None, false))
    Assert.Equal(" LIMIT -1 OFFSET 20", sqlite.FormatLimitOffset(None, Some 20, false))
    Assert.Equal("", sqlite.FormatLimitOffset(None, None, false))

[<Fact>]
let ``FormatLimitOffset produces dialect-accurate pagination clauses for SqlServer and Oracle`` () =
    let mssql = SqlDialect.SqlServer.Dialect
    let oracle = SqlDialect.Oracle.Dialect
    Assert.Equal(" OFFSET 5 ROWS FETCH NEXT 10 ROWS ONLY", mssql.FormatLimitOffset(Some 10, Some 5, true))
    Assert.Equal(" OFFSET 5 ROWS FETCH NEXT 10 ROWS ONLY", oracle.FormatLimitOffset(Some 10, Some 5, true))
    Assert.Equal(" OFFSET 0 ROWS FETCH NEXT 10 ROWS ONLY", mssql.FormatLimitOffset(Some 10, None, true))
    Assert.Equal(" OFFSET 20 ROWS", mssql.FormatLimitOffset(None, Some 20, true))
    Assert.Equal("", mssql.FormatLimitOffset(None, None, true))

[<Fact>]
let ``SupportsRecursiveCteKeyword is correctly configured across dialects`` () =
    Assert.True(SqlDialect.Sqlite.Dialect.SupportsRecursiveCteKeyword)
    Assert.True(SqlDialect.PostgreSql.Dialect.SupportsRecursiveCteKeyword)
    Assert.False(SqlDialect.SqlServer.Dialect.SupportsRecursiveCteKeyword)
    Assert.True(SqlDialect.MySql.Dialect.SupportsRecursiveCteKeyword)

[<Fact>]
let ``fromDialect correctly identifies dialects by name string`` () =
    Assert.Equal(SqlDialect.PostgreSql, SqlDialect.fromDialect PostgreSqlDialect.Instance)
    Assert.Equal(SqlDialect.SqlServer, SqlDialect.fromDialect SqlServerDialect.Instance)
    Assert.Equal(SqlDialect.Sqlite, SqlDialect.fromDialect SqliteDialect.Instance)
    Assert.Equal(SqlDialect.Oracle, SqlDialect.fromDialect OracleDialect.Instance)
