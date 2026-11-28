module RecordReadersUnitTests

open System
open Xunit
open FSharpQueryStudio.Connectors

[<Fact>]
let ``IsSentinelString identifies empty, whitespace, and null string representations`` () =
    Assert.True(RecordReaders.IsSentinelString null)
    Assert.True(RecordReaders.IsSentinelString "")
    Assert.True(RecordReaders.IsSentinelString "   ")
    Assert.True(RecordReaders.IsSentinelString "NULL")
    Assert.True(RecordReaders.IsSentinelString "null")
    Assert.True(RecordReaders.IsSentinelString "None")

[<Fact>]
let ``IsSentinelString returns false for meaningful text data`` () =
    Assert.False(RecordReaders.IsSentinelString "hello")
    Assert.False(RecordReaders.IsSentinelString "0")
    Assert.False(RecordReaders.IsSentinelString "active")

[<Fact>]
let ``TryParseNormalizedDecimal successfully parses valid invariant decimal strings`` () =
    let ok1, val1 = RecordReaders.TryParseNormalizedDecimal "123.45"
    let ok2, val2 = RecordReaders.TryParseNormalizedDecimal "-99.9"
    Assert.True(ok1)
    Assert.Equal(123.45M, val1)
    Assert.True(ok2)
    Assert.Equal(-99.9M, val2)

[<Fact>]
let ``TryParseNormalizedDecimal returns false for invalid non-numeric strings`` () =
    let ok1, _ = RecordReaders.TryParseNormalizedDecimal "not-a-number"
    let ok2, _ = RecordReaders.TryParseNormalizedDecimal "abc.def"
    Assert.False(ok1)
    Assert.False(ok2)

[<Fact>]
let ``TryParseNormalizedDouble successfully parses numeric doubles`` () =
    let ok1, val1 = RecordReaders.TryParseNormalizedDouble "3.14159"
    let ok2, val2 = RecordReaders.TryParseNormalizedDouble "-0.001"
    Assert.True(ok1)
    Assert.Equal(3.14159, val1, 4)
    Assert.True(ok2)
    Assert.Equal(-0.001, val2, 4)

[<Fact>]
let ``ConvertValue converts integer to target types correctly`` () =
    let boxed = box 42
    let asInt64 = RecordReaders.ConvertValue boxed typeof<int64>
    let asDecimal = RecordReaders.ConvertValue boxed typeof<decimal>
    let asString = RecordReaders.ConvertValue boxed typeof<string>
    Assert.Equal(box 42L, asInt64)
    Assert.Equal(box 42M, asDecimal)
    Assert.Equal(box "42", asString)

[<Fact>]
let ``ConvertValue handles DBNull and null by returning default for type`` () =
    Assert.Equal(box "", RecordReaders.ConvertValue DBNull.Value typeof<string>)
    Assert.Equal(box 0, RecordReaders.ConvertValue null typeof<int>)
    Assert.Null(RecordReaders.ConvertValue null typeof<obj>)
