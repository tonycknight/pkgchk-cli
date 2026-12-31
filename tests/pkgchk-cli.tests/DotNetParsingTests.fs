namespace pkgchk.tests

open Xunit
open FsUnit.Xunit

module DotNetParsingTests =

    let getFile filename =
        let assembly = System.Reflection.Assembly.GetExecutingAssembly()
        let nspace = assembly.GetExportedTypes().[0].Namespace
        assembly.GetManifestResourceStream($"{nspace}.{filename}")

    [<Fact>]
    let ``parsePackagePath returns common roots for dependency paths`` () =
        use f = getFile "SampleNugetWhy.txt"
        use reader = new System.IO.StreamReader(f)

        let paths =
            reader.ReadToEnd()
            |> pkgchk.DotNetParsing.parsePackagePath
            |> List.map (fun path ->
                path.projectPath,
                path.framework,
                path.package.packageId,
                path.inheritance |> List.map (fun package -> package.packageId))

        let expected =
            [
                for root in [ "FSharp.Core"; "FSharp.Data"; "FSharp.SystemTextJson" ] do
                    for framework in [ "net10.0"; "net8.0"; "net9.0" ] do
                        let ancestry =
                            if root = "FSharp.Core" then
                                [ "pkgchk-cli" ]
                            else
                                [ "pkgchk-cli"; root ]

                        yield "pkgchk-cli", framework, "FSharp.Core", ancestry
                for root in [ "FsCheck.Xunit.v3"; "FSharp.Core"; "FsUnit.xUnit"; "pkgchk-cli" ] do
                    let ancestry =
                        if root = "FSharp.Core" then
                            [ "pkgchk-cli.tests" ]
                        elif root = "FsCheck.Xunit.v3" then
                            [ "pkgchk-cli.tests"; root; "FsCheck" ]
                        else
                            [ "pkgchk-cli.tests"; root ]

                    yield "pkgchk-cli.tests", "net10.0", "FSharp.Core", ancestry
                for root in [ "FsCheck.Xunit.v3"; "FSharp.Core"; "FsUnit.xUnit"; "pkgchk-cli" ] do
                    let ancestry =
                        if root = "FSharp.Core" then
                            [ "pkgchk-cli.tests.integration" ]
                        elif root = "FsCheck.Xunit.v3" then
                            [ "pkgchk-cli.tests.integration"; root; "FsCheck" ]
                        else
                            [ "pkgchk-cli.tests.integration"; root ]

                    yield "pkgchk-cli.tests.integration", "net10.0", "FSharp.Core", ancestry
            ]

        paths |> should equal expected

    [<Fact>]
    let ``parsePackagePath supports package at-version notation`` () =
        use f = getFile "SampleNugetWhy2.txt"
        use reader = new System.IO.StreamReader(f)

        let paths =
            reader.ReadToEnd()
            |> pkgchk.DotNetParsing.parsePackagePath
            |> List.map (fun path ->
                path.projectPath,
                path.framework,
                path.package.packageId,
                path.package.packageVersion,
                path.inheritance |> List.map (fun package -> package.packageId))

        paths
        |> should equal
            [
                "TestProject.Tests.Unit",
                "net10.0",
                "xunit.v3.assert",
                "4.0.4",
                [ "TestProject.Tests.Unit"; "xunit.v3"; "xunit.v3.mtp-v2" ]
                "TestProject.Tests.Integration",
                "net10.0",
                "xunit.v3.assert",
                "4.0.4",
                [ "TestProject.Tests.Integration"; "xunit.v3"; "xunit.v3.mtp-v2" ]
            ]

    [<Fact>]
    let ``parsePackagePath joins wrapped package names`` () =
        let output =
            """Project 'Unit' has the following dependency graph(s) for 'xunit.v3.assert':

  [net10.0]
  └── xunit.v3@4.0.4 (>= 4.0.4)
      └── xunit.v3.mtp-
          v2@4.0.4 (= 4.0.4)
          └── xunit.v3.ass
              ert@4.0.4 (= 4.0.4)"""

        let paths = pkgchk.DotNetParsing.parsePackagePath output

        paths
        |> List.map (fun path ->
            path.projectPath,
            path.package.packageId,
            path.package.packageVersion,
            path.inheritance |> List.map (fun package -> package.packageId))
        |> should equal
            [
                "Unit",
                "xunit.v3.assert",
                "4.0.4",
                [ "Unit"; "xunit.v3"; "xunit.v3.mtp-v2" ]
            ]

    [<Fact>]
    let ``parsePackagePath joins wrapped project dependency header`` () =
        let output =
            """Project 'Unit' has the following dependency
    graph(s) for 'xunit.v3.assert':

  [net10.0]
  └── xunit.v3@4.0.4 (>= 4.0.4)
      └── xunit.v3.mtp-v2@4.0.4 (= 4.0.4)
          └── xunit.v3.assert@4.0.4 (= 4.0.4)"""

        let paths = pkgchk.DotNetParsing.parsePackagePath output

        paths
        |> List.map (fun path ->
            path.projectPath,
            path.package.packageId,
            path.package.packageVersion,
            path.inheritance |> List.map (fun package -> package.packageId))
        |> should equal
            [
                "Unit",
                "xunit.v3.assert",
                "4.0.4",
                [ "Unit"; "xunit.v3"; "xunit.v3.mtp-v2" ]
            ]

    [<Fact>]
    let ``parsePackagePath joins wrapped project header with leading whitespace`` () =
        let output =
            """Project 'Unit' has the following dependency
      graph(s) for 'xunit.v3.assert':

  [net10.0]
  └── xunit.v3@4.0.4 (>= 4.0.4)
      └── xunit.v3.mtp-v2@4.0.4 (= 4.0.4)
          └── xunit.v3.assert@4.0.4 (= 4.0.4)"""

        let paths = pkgchk.DotNetParsing.parsePackagePath output

        paths |> List.map (fun path -> path.projectPath, path.package.packageId) |> should equal [ "Unit", "xunit.v3.assert" ]

    [<Theory>]
    [<InlineData(" ")>]
    [<InlineData("ABC")>]
    let ``parseVulnerabilities of plain text`` (text) =
        match text |> pkgchk.DotNetParsing.parseVulnerabilities with
        | Choice2Of2 msg -> ignore 0
        | _ -> failwith "No error raised"

    [<Fact>]
    let ``parseVulnerabilities for empty results`` () =

        use f = getFile "ScaSampleEmpty.json"

        use reader = new System.IO.StreamReader(f)

        let r = reader.ReadToEnd() |> pkgchk.DotNetParsing.parseVulnerabilities

        match r with
        | Choice1Of2 xs ->
            match xs with
            | [] -> ignore 0
            | _ -> failwith "Unrecognised list returned"
        | _ -> failwith "No error raised"


    [<Fact>]
    let ``parseVulnerabilities for vulnerabilities`` () =

        use f = getFile "ScaSampleWithVulnerabilities.json"

        use reader = new System.IO.StreamReader(f)

        let r = reader.ReadToEnd() |> pkgchk.DotNetParsing.parseVulnerabilities

        match r with
        | Choice1Of2 xs ->
            match xs with
            | [] -> failwith "Empty list returned"
            | [ x; y ] ->
                x.framework |> should equal "net7.0"
                x.packageId |> should equal "System.Net.Http"
                x.resolvedVersion |> should equal "4.3.0"
                x.severity |> should equal "Critical"
                x.advisoryUri |> should not' (be NullOrEmptyString)

                y.framework |> should equal "net7.0"
                y.packageId |> should equal "System.Text.RegularExpressions"
                y.resolvedVersion |> should equal "4.3.1"
                y.severity |> should equal "High"
                y.advisoryUri |> should not' (be NullOrEmptyString)
            | _ -> failwith "Unrecognised list returned"
        | _ -> failwith "No error raised"

    [<Theory>]
    [<InlineData(" ")>]
    [<InlineData("ABC")>]
    let ``parsePackageTree of plain text`` (text) =
        match text |> pkgchk.DotNetParsing.parsePackageTree with
        | Choice2Of2 msg -> ignore 0
        | _ -> failwith "No error raised"

    [<Fact>]
    let ``parsePackageTree for empty results`` () =

        use f = getFile "ScaSampleEmpty.json"

        use reader = new System.IO.StreamReader(f)

        let r = reader.ReadToEnd() |> pkgchk.DotNetParsing.parsePackageTree

        match r with
        | Choice1Of2 xs ->
            match xs with
            | [] -> ignore 0
            | _ -> failwith "Unrecognised list returned"
        | _ -> failwith "No error raised"


    [<Fact>]
    let ``parsePackageTree for dependencies`` () =

        use f = getFile "PackageDependencyTreeSample.json"

        use reader = new System.IO.StreamReader(f)

        let r = reader.ReadToEnd() |> pkgchk.DotNetParsing.parsePackageTree

        match r with
        | Choice1Of2 xs ->
            match xs with
            | [] -> failwith "Empty list returned"
            | x :: t when t |> List.length = 229 ->
                x.framework |> should equal "net7.0"
                x.packageId |> should equal "FSharp.Core"
                x.resolvedVersion |> should equal "8.0.100"
                x.severity |> should equal ""
                x.advisoryUri |> should equal ""

            | _ -> failwith "Unrecognised list returned"
        | _ -> failwith "No error raised"
