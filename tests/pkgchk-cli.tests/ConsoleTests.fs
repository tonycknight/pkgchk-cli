namespace pkgchk.tests

open FsUnit.Xunit
open FsCheck.Xunit
open pkgchk.Console
open Xunit

module ConsoleTests =

    let rowCellsAsMarkup (row: Spectre.Console.TableRow) =
        row |> Seq.map (fun r -> r :?> Spectre.Console.Markup)

    let markupsHaveContent (values: seq<Spectre.Console.Markup>) =
        values |> Seq.forall (fun v -> v.Length > 0)

    [<Property(Arbitrary = [| typeof<AlphaNumericString> |], Verbose = true)>]
    let ``formatProject returns yellow`` proj =

        let r = colouriseProject proj

        r |> should haveSubstring "yellow"
        r |> should haveSubstring proj

    [<Theory>]
    [<InlineData("", "yellow")>]
    [<InlineData("Unknown", "yellow")>]
    [<InlineData("High", "red")>]
    [<InlineData("Critical", "italic red")>]
    [<InlineData("Moderate", "#f57a51")>]
    let ``formatSeverity returns colouration`` value expected =
        let r = colouriseSeverity value

        r |> should haveSubstring expected

    [<Property>]
    let ``nugetLinkPkgVsn produces link`` (package: FsCheck.NonEmptyString, version: FsCheck.NonEmptyString) =
        let r = pkgchk.Console.nugetLinkPkgVsn package.Get version.Get

        r.IndexOf("https://www.nuget.org/packages") >= 0
        && r.IndexOf(package.Get) >= 0
        && r.IndexOf(version.Get) >= 0

    [<Property>]
    let ``nugetLinkPkgSuggestion produces link`` (package: FsCheck.NonEmptyString, suggestion: FsCheck.NonEmptyString) =
        let r = pkgchk.Console.nugetLinkPkgSuggestion package.Get suggestion.Get

        r.IndexOf("https://www.nuget.org/packages") >= 0
        && r.IndexOf(package.Get) >= 0
        && r.IndexOf(suggestion.Get) >= 0


    [<Fact>]
    let ``table produces console table`` () =
        let t = pkgchk.Console.table ()

        t.Border |> should equal Spectre.Console.TableBorder.None
        t.ShowHeaders |> should equal false
        t.Columns.Count |> should equal 0
        t.Rows.Count |> should equal 0

    [<Fact>]
    let ``tableColumn produces columns`` () =
        let t = pkgchk.Console.table ()
        let t2 = t |> pkgchk.Console.tableColumn "name"

        t2.Columns.Count |> should equal 1
        t2 |> should equal t

    [<Fact>]
    let ``renderPath merges common intermediaries and puts target before project tails`` () =
        let package packageId packageVersion : pkgchk.PackageId =
            {
                packageId = packageId
                packageVersion = packageVersion
            }

        let target = package "FSharp.Core" "10.1.405"
        let project = package "app" ""
        let shared = package "Shared.Dependency" "1.0.0"
        let first = package "First.Leaf" "1.0.0"
        let second = package "Second.Leaf" "2.0.0"

        let paths =
            [ [ target; shared; first; project ]; [ target; shared; second; project ] ]

        let rendered = pkgchk.Console.renderPath paths
        let text = rendered |> pkgchk.String.joinLines

        text.IndexOf("FSharp.Core")
        |> should be (lessThan (text.IndexOf("Shared.Dependency")))

        text.IndexOf("Shared.Dependency")
        |> should be (lessThan (text.IndexOf("First.Leaf")))

        text.IndexOf("First.Leaf") |> should be (lessThan (text.IndexOf("app")))
        text |> should haveSubstring "Second.Leaf"
        text |> should haveSubstring "├──"
        text |> should haveSubstring "└──"

        text.Split([| "Shared.Dependency" |], System.StringSplitOptions.None).Length - 1
        |> should equal 1

        rendered |> List.last |> should haveSubstring "app"

    [<Property(Arbitrary = [| typeof<AlphaNumericString> |], Verbose = true)>]
    let ``hitSummaryRow yields non-empty values`` (value: pkgchk.ScaHitSummary) =
        let result = pkgchk.Console.hitSummaryRow value

        result |> Array.exists (pkgchk.String.isNotEmpty >> not) |> not

    [<Property(Arbitrary = [| typeof<AlphaNumericString> |], Verbose = true)>]
    let ``hitSummaryRow yields formatted values`` (value: pkgchk.ScaHitSummary) =
        let result = pkgchk.Console.hitSummaryRow value

        result |> Array.exists (fun r -> r = pkgchk.Rendering.formatHitKind value.kind)
        && result |> Array.exists (fun r -> r.IndexOf(value.severity) >= 0)
        && result |> Array.exists (fun r -> r.IndexOf(value.count.ToString()) >= 0)

    [<Property(Arbitrary = [| typeof<AlphaNumericString> |], Verbose = true)>]
    let ``hitSummaryTable produces table containing row`` (value: pkgchk.ScaHitSummary) =
        let values = [ value ]

        let t = pkgchk.Console.hitSummaryTable values

        t.Rows.Count = 1
        && t.Columns.Count = 3
        // Spectre.Console.Testing for a later iteration,
        // but for now Markup objects do not expose their contents, hence we check for basic existence
        && t.Rows |> Seq.collect rowCellsAsMarkup |> markupsHaveContent

    [<Property(Arbitrary = [| typeof<AlphaNumericString> |], Verbose = true)>]
    let ``vulnerabilitySummaryTitle returns appropriate title`` (hits: pkgchk.ScaHit list) =
        let result =
            pkgchk.Console.vulnerabilitySummaryTitle hits |> pkgchk.String.joinLines

        match hits with
        | [] -> result.StartsWith("[lime]No vulnerabilities found!")
        | xs -> result.StartsWith("[red]Vulnerabilities found!")

    [<Property(Arbitrary = [| typeof<AlphaNumericString> |], Verbose = true)>]
    let ``hitPackage produces nuget link`` (hit: pkgchk.ScaHit) =
        match pkgchk.Console.hitPackage hit |> List.ofSeq with
        | [ h ] -> h.Contains($"https://www.nuget.org/packages/{hit.packageId}/{hit.resolvedVersion}")
        | _ -> false

    [<Property(Arbitrary = [| typeof<AlphaNumericString> |], Verbose = true)>]
    let ``hitAdvisory produces appropriate rows`` (hit: pkgchk.ScaHit) =
        let result = pkgchk.Console.hitAdvisory hit |> List.ofSeq

        match result with
        | [ r ] -> r.Contains(hit.advisoryUri)
        | _ -> false

    [<Property(Arbitrary = [| typeof<AlphaNumericString> |], Verbose = true)>]
    let ``hitAdvisory on empty advisoryUri produces empty set`` (hit: pkgchk.ScaHit) =
        let result =
            hit
            |> (fun h -> { h with advisoryUri = "" })
            |> pkgchk.Console.hitAdvisory
            |> List.ofSeq

        result |> Seq.isEmpty

    [<Property(Arbitrary = [| typeof<AlphaNumericString> |], Verbose = true)>]
    let ``formatSeverities produces severities`` (severities: string[]) =
        let result =
            severities |> pkgchk.Console.formatSeverities |> pkgchk.String.joinLines

        result |> pkgchk.String.isNotEmpty
        && severities |> Array.forall result.Contains
        && result.Contains "Vulnerabilities found matching"
