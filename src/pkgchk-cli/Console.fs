namespace pkgchk

open System
open System.Collections.Concurrent
open Spectre.Console
open Tk.Nuget

module Console =
    let toRenderable x =
        x :> Spectre.Console.Rendering.IRenderable

    let markup (style: string) (value: string) = $"[{style}]{value}[/]"
    let italic = markup "italic"
    let white = markup Rendering.white
    let green = markup Rendering.green
    let cyan = markup Rendering.cyan
    let lightcyan = markup Rendering.lightcyan
    let darkcyan = markup Rendering.darkcyan
    let yellow = markup Rendering.yellow
    let orange = markup Rendering.orange
    let blue = markup Rendering.cornflowerblue
    let error = markup Rendering.red
    let lightgrey = markup Rendering.lightgrey

    let grey =
        match Environment.isRunningGithub with
        | true -> Rendering.lightgrey
        | _ -> Rendering.grey
        |> markup

    let table () =
        let table = new Table()
        table.Border <- TableBorder.None
        table.ShowHeaders <- false
        table

    let tableColumn (name: string) (table: Table) = table.AddColumn(name)

    let colouriseReason value =
        let colour = Rendering.reasonColour value
        value |> markup colour

    let colouriseSeverity value =
        let code =
            $"{Rendering.severityStyle value} {Rendering.severityColour value}"
            |> String.trim

        value |> markup code

    let colouriseProject = markup $"bold {Rendering.yellow}"

    let nugetLinkPkgVsn package version =
        let url = $"{Rendering.nugetPrefix}/{package}/{version}"
        $"[link={url}]{package} {version}[/]"

    let nugetLinkPkgVsnOnly package version =
        let url = $"{Rendering.nugetPrefix}/{package}/{version}"
        $"[link={url}]{version}[/]"

    let nugetLinkPkgSuggestion package suggestion =
        let url = $"{Rendering.nugetPrefix}/{package}"
        $"[link={url}]{package} {suggestion}[/]"

    let hitFramework =

        let last = new ConcurrentDictionary<string, (string * string)>()
        last.[""] <- ("", "")

        let switchColour value =
            match value with
            | Rendering.cornflowerblue -> Rendering.lightcornflowerblue
            | _ -> Rendering.cornflowerblue

        fun framework ->
            let t = last.[""]
            let mutable colour = snd t

            if String.toLower framework <> fst t then
                colour <- switchColour colour
                last.[""] <- (String.toLower framework, colour)

            framework |> markup colour

    let vulnerabilitySummaryTitle hits =
        match hits with
        | [] -> seq { green "No vulnerabilities found!" }
        | _ -> seq { error "Vulnerabilities found!" }

    let formatSeverities severities =
        severities
        |> Seq.map colouriseSeverity
        |> List.ofSeq
        |> String.joinPretty ", " " or "
        |> sprintf "Vulnerabilities found matching %s"
        |> italic
        |> Seq.singleton

    let projectTable (project: string) =
        let table = table () |> tableColumn ""
        $"Project {project}" |> colouriseProject |> Array.singleton |> table.AddRow

    let hitPackage (hit: ScaHit) =
        match hit.kind with
        | ScaHitKind.VulnerabilityTransitive
        | ScaHitKind.Vulnerability
        | ScaHitKind.Dependency
        | ScaHitKind.DependencyTransitive ->
            $"{hitFramework hit.framework} {nugetLinkPkgVsn hit.packageId hit.resolvedVersion |> markup Rendering.lightcyan}"
        | ScaHitKind.Deprecated ->
            $"{hitFramework hit.framework} {nugetLinkPkgVsn hit.packageId hit.resolvedVersion |> lightcyan}"
        | x -> failwith $"Unrecognised value {x}"
        |> Seq.singleton

    let hitAdvisory hit =
        seq {
            if String.isNotEmpty hit.advisoryUri then
                italic hit.advisoryUri
        }

    let hitSeverities (hit: ScaHit) =
        seq {
            if hit.severity |> String.isNotEmpty then
                yield colouriseSeverity hit.severity

            yield! hit.reasons |> Seq.map colouriseReason
        }
        |> Seq.filter String.isNotEmpty
        |> String.joinLines

    let hitReasons hit =
        seq {
            if
                (hit.reasons |> Array.isEmpty |> not)
                && String.isNotEmpty hit.suggestedReplacement
            then
                yield
                    (match (hit.suggestedReplacement, hit.alternativePackageId) with
                     | "", _ -> ""
                     | x, y when x <> "" && y <> "" -> nugetLinkPkgSuggestion y x |> cyan |> sprintf "Use %s"
                     | x, _ -> x |> cyan |> sprintf "Use %s")
                    |> italic
        }


    let packageDetails (hit: ScaHit) =
        let trimNewLines (value: string) =
            value.Split([| '\n'; '\r' |], StringSplitOptions.RemoveEmptyEntries)
            |> Seq.map String.trim
            |> Seq.filter String.isNotEmpty
            |> String.joinLines

        match hit.metadata with
        | None -> []
        | Some meta ->
            [
                meta.projectUrl |> Option.map green |> Option.defaultValue ""
                sprintf
                    "%s %s"
                    (match (meta.license |> Option.ofNull |> Option.defaultValue "", meta.licenseUrl) with
                     | ("", Some url) -> url |> yellow
                     | ("", None) -> "No licence given" |> yellow
                     | (l, _) -> l |> yellow)
                    (meta.authors |> darkcyan)
                |> italic
                meta.description
                |> trimNewLines
                |> Option.nonEmpty
                |> Option.map (Markup.Escape >> lightgrey >> italic)
                |> Option.defaultValue ""
                meta.tags
                |> Option.nonEmpty
                |> Option.map (String.trim >> Markup.Escape >> grey >> italic)
                |> Option.defaultValue ""
            ]
            |> List.filter String.isNotEmpty

    let hitDetails (hit: ScaHit) =
        seq {
            hitPackage hit
            hitAdvisory hit
            hitReasons hit
            packageDetails hit
        }
        |> Seq.collect id
        |> Seq.filter String.isNotEmpty
        |> String.joinLines

    let hitRow (hit: ScaHit) =
        [| Rendering.formatHitKind hit.kind; hitSeverities hit; hitDetails hit |]

    let hitGroupTable (hits: seq<ScaHit>) =
        let table =
            table ()
            |> tableColumn "Kind"
            |> tableColumn "Severity"
            |> tableColumn "Resolution"

        table.Columns[0].Width <- Rendering.maxHitKindLength ()

        let rows = hits |> Seq.map hitRow

        rows |> Seq.iter (fun r -> table.AddRow r |> ignore)

        table

    let hitsTable (hits: seq<ScaHit>) =
        let table = table () |> tableColumn ""

        let innerTables =
            hits
            |> Seq.groupBy (fun x -> x.projectPath)
            |> Seq.sortBy fst
            |> Seq.collect (fun (project, hits) ->
                seq {
                    project |> projectTable |> toRenderable
                    hits |> hitGroupTable |> toRenderable
                    new Text("") |> toRenderable
                })

        innerTables |> Seq.iter (fun tr -> table.AddRow tr |> ignore)

        table

    let renderPath (fullPaths: bool) (paths: PackageId list list) =
        let renderPackage (package: PackageId) isHead isTail =
            match (isHead, isTail) with
            | (true, _) -> $"{package.packageId} {package.packageVersion}" |> cyan
            | (_, true) -> $"{package.packageId} {package.packageVersion}" |> yellow
            | _ -> $"{package.packageId} {package.packageVersion}"

        let rec renderLevel prefix isRoot (paths: PackageId list list) =
            let packages = paths |> List.choose List.tryHead |> List.distinct

            packages
            |> List.mapi (fun index package ->
                let isLastSibling = index = packages.Length - 1
                let matchingPaths =
                    paths
                    |> List.choose (function
                        | head :: tail when head = package -> Some tail
                        | _ -> None)
                let hasChildren = matchingPaths |> List.exists (List.isEmpty >> not)
                let connector =
                    if isRoot then ""
                    elif isLastSibling then "└── "
                    else "├── "
                let line = prefix + connector + renderPackage package isRoot (not hasChildren)

                if fullPaths && hasChildren then
                    let childPrefix =
                        prefix
                        + if isRoot then ""
                          elif isLastSibling then "    "
                          else "│   "
                    line :: renderLevel childPrefix false matchingPaths
                else
                    [ line ])
            |> List.concat

        paths |> List.distinct |> renderLevel "" true

    let packageInheritenceTable (fullPaths: bool) (results: seq<PackagePath>) =

        let result =
            table ()
            |> tableColumn "Project"
            |> tableColumn "Framework"
            |> tableColumn "Package"

        let innerRows =
            results
            |> Seq.groupBy (fun x -> x.projectPath)
            |> Seq.collect (fun (project, results) ->
                
                let resultsByFramework = results |> Seq.groupBy (fun x -> x.framework)
                
                let path (p: PackagePath) = p.package :: List.rev p.inheritance

                resultsByFramework
                    |> Seq.map (fun (framework, xs) ->
                        let framework = hitFramework framework
                        let paths = xs |> Seq.map path |> List.ofSeq |> renderPath fullPaths
                        let pathLine = paths |> String.join $"{Environment.NewLine}"
                        [| colouriseProject project; framework; pathLine |])
                )
        
        innerRows |> Seq.iter (fun tr -> result.AddRow tr |> ignore)
        
        result

    let vulnerabilityHeadlineTable hits =
        let table = table () |> tableColumn ""

        let title = hits |> vulnerabilitySummaryTitle |> Array.ofSeq

        table.AddRow title

    let noscanHeadlineTable () =
        let table = table () |> tableColumn ""

        [| green "Nothing found!" |] |> table.AddRow

    let severitySettingsTable severities =
        let table = table () |> tableColumn ""

        let row = formatSeverities severities |> Array.ofSeq

        table.AddRow row

    let hitSummaryRow (value: ScaHitSummary) =
        let fmtSeverity kind severity =
            match kind with
            | ScaHitKind.VulnerabilityTransitive
            | ScaHitKind.Vulnerability -> colouriseSeverity severity
            | ScaHitKind.Deprecated -> colouriseReason severity
            | ScaHitKind.Dependency
            | ScaHitKind.DependencyTransitive -> severity
            | x -> failwith $"Unrecognised value {x}"

        let fmtCount value =
            match value with
            | 1 -> $"{value} hit"
            | _ -> $"{value} hits"

        [|
            Rendering.formatHitKind value.kind
            fmtSeverity value.kind value.severity
            fmtCount value.count
        |]

    let hitSummaryTable (counts: seq<ScaHitSummary>) =
        let table =
            table () |> tableColumn "Kind" |> tableColumn "Severity" |> tableColumn "Counts"

        let rows = counts |> Seq.map hitSummaryRow

        rows |> Seq.iter (table.AddRow >> ignore)

        table


    let metadataLicenceDetails (metadata: PackageMetadata) =
        seq {
            metadata.License |> Option.nullDefault ""

            metadata.LicenseUrl
            |> Option.ofNull
            |> Option.map _.ToString()
            |> Option.defaultValue ""
        }
        |> Seq.filter String.isNotEmpty
        |> String.join Environment.NewLine
        |> Markup.Escape

    let metadataPackageDetails (metadata: PackageMetadata) =
        seq {
            nugetLinkPkgVsn metadata.Id metadata.Version |> lightcyan
            metadata.Description |> Markup.Escape |> lightgrey |> italic
        }
        |> String.join Environment.NewLine

    let metadataAuthors (metadata: PackageMetadata) =
        metadata.Authors |> Markup.Escape |> cyan |> italic

    let metadataProject (metadata: PackageMetadata) =
        metadata.ProjectUrl
        |> Option.ofNull
        |> Option.map _.ToString()
        |> Option.defaultValue ""
        |> Markup.Escape
        |> green

    let metadataReadme (metadata: PackageMetadata) =
        metadata.ReadmeUrl
        |> Option.ofNull
        |> Option.map _.ToString()
        |> Option.defaultValue ""
        |> Markup.Escape
        |> green

    let metadataTags (metadata: PackageMetadata) =
        metadata.Tags |> Markup.Escape |> grey |> italic

    let metadataSingleTable (metadata: PackageMetadata) =
        let table = table () |> tableColumn "" |> tableColumn ""

        table.AddRow [| "Package"; metadataPackageDetails metadata |] |> ignore

        if metadata.Authors <> "" then
            table.AddRow [| grey "Authors"; metadataAuthors metadata |] |> ignore

        let licenceLines = metadataLicenceDetails metadata

        if licenceLines <> "" then
            table.AddRow [| grey "Licence"; licenceLines |> yellow |] |> ignore

        if metadata.ProjectUrl |> Option.ofNull |> Option.isSome then
            table.AddRow [| grey "Project"; metadataProject metadata |] |> ignore

        if metadata.ReadmeUrl |> Option.ofNull |> Option.isSome then
            table.AddRow [| grey "Readme"; metadataReadme metadata |] |> ignore

        if metadata.Tags <> "" then
            table.AddRow [| grey "Tags"; metadataTags metadata |] |> ignore

        let deprecation = metadata.Deprecation |> Option.ofNull

        if deprecation |> Option.isSome then
            let lines =
                seq {
                    ":warning:  This version is deprecated." |> error
                    deprecation.Value.Description |> italic |> lightgrey

                    if deprecation.Value.AlternatePackage |> Option.ofNull |> Option.isSome then
                        sprintf
                            "Consider using %s %s instead."
                            deprecation.Value.AlternatePackage.Name
                            deprecation.Value.AlternatePackage.Range
                        |> Markup.Escape
                        |> yellow
                }
                |> String.join Environment.NewLine

            table.AddRow [| grey "Deprecation"; lines |] |> ignore
        else
            table.AddRow [| green ":check_mark_button: The package is not deprecated." |]
            |> ignore

        if metadata.Vulnerabilities |> Seq.isEmpty |> not then

            let message =
                seq {
                    ":warning:  This version has known vulnerabilities." |> error

                    yield!
                        metadata.Vulnerabilities
                        |> Seq.sortByDescending (fun v -> v.Severity)
                        |> Seq.map (fun v -> $"{v.Severity.ToString() |> error} {v.AdvisoryUrl |> yellow}")
                }
                |> String.join Environment.NewLine

            table.AddRow [| grey "Vulnerabilities"; message |] |> ignore
        else
            table.AddRow [| green ":check_mark_button: No vulnerabilities found." |]
            |> ignore

        table

    let metadataVersionsTable (versions: PackageMetadata[]) =
        let table = table () |> tableColumn "" |> tableColumn ""

        let metadata =
            match versions |> Seq.filter (fun v -> v.IsPrerelease |> not) |> Seq.tryHead with
            | Some v -> v
            | None -> versions |> Seq.head

        // emit the details of this version to describe the package as a whole
        table.AddRow [| "Package"; metadataPackageDetails metadata |] |> ignore

        if metadata.Authors <> "" then
            table.AddRow [| grey "Authors"; metadataAuthors metadata |] |> ignore

        let licenceLines = metadataLicenceDetails metadata

        if licenceLines <> "" then
            table.AddRow [| grey "Licence"; licenceLines |> yellow |] |> ignore

        if metadata.ProjectUrl |> Option.ofNull |> Option.isSome then
            table.AddRow [| grey "Project"; metadataProject metadata |] |> ignore

        if metadata.ReadmeUrl |> Option.ofNull |> Option.isSome then
            table.AddRow [| grey "Readme"; metadataReadme metadata |] |> ignore

        if metadata.Tags <> "" then
            table.AddRow [| grey "Tags"; metadataTags metadata |] |> ignore

        // now enumerate the versions
        table.AddRow [| "Versions"; "" |] |> ignore

        versions
        |> Seq.rev
        |> Seq.iter (fun v ->
            let lines =
                seq {
                    let mutable safe = true

                    match (v.Published.HasValue, v.IsPrerelease) with
                    | (true, true) ->
                        $"Published {v.Published.Value.Date:``yyyy-MM-dd``}"
                        + (yellow " Prerelease version")
                    | (true, false) -> $"Published {v.Published.Value.Date:``yyyy-MM-dd``}"
                    | (false, true) -> yellow "Prerelease version"
                    | _ -> ""

                    if v.Deprecation |> Option.ofNull |> Option.isSome then
                        error ":warning:  This version is deprecated."
                        safe <- false

                    if v.Vulnerabilities |> Seq.isEmpty |> not then
                        error ":warning:  This version has known vulnerabilities."
                        safe <- false

                    if safe then
                        green ":check_mark_button: No known vulnerabilities or deprecations."

                }
                |> String.join Environment.NewLine

            let vsn = nugetLinkPkgVsnOnly metadata.Id v.Version |> cyan
            table.AddRow [| vsn; lines |] |> ignore)

        table

    let packageScanTable (scans: PackageAutomationProperty[]) =
        match scans with
        | [||] ->
            let table = table () |> tableColumn ""

            table.AddRow [| green ":check_mark_button: No package automation found." |]
            |> ignore

            table
        | scans ->
            let table = table () |> tableColumn "" |> tableColumn ""
            table.AddRow [| orange ":warning:  Package automation found."; "" |] |> ignore

            scans
            |> Seq.map (fun s -> [| cyan s.propertyType; yellow s.path |])
            |> Seq.iter (table.AddRow >> ignore)

            table
