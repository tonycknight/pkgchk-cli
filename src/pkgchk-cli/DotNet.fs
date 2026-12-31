namespace pkgchk

open System
open FSharp.Data

type ScaVulnerabilityData = JsonProvider<"ScaVulnerabilitySample.json">
type ScaPackageTreeData = JsonProvider<"PackageDependencyTreeSample.json">

type DotNetScanContext =
    {
        services: ServiceContext
        projectPath: string
        includeVulnerabilities: bool
        includeTransitives: bool
        includeDeprecations: bool
        includeDependencies: bool
        includeOutdated: bool
    }

module DotNetParsing =
    let parsePackagePath (output: string) : PackagePath list =
        let results = ResizeArray<PackagePath>()
        let nodes = ResizeArray<int * PackageId>()
        let frameworks = ResizeArray<string>()
        let mutable projectPath = ""
        let mutable targetPackageId = ""
        let mutable inDependencyGraph = false

        let flushNodes () =
            if inDependencyGraph && frameworks.Count > 0 && nodes.Count > 0 then
                let nodeArray = nodes.ToArray()
                let project =
                    {
                        packageId = projectPath
                        packageVersion = ""
                    }

                for rootIndex in 0 .. nodeArray.Length - 1 do
                    if fst nodeArray.[rootIndex] = 0 then
                        let subtreeEnd =
                            [ rootIndex + 1 .. nodeArray.Length - 1 ]
                            |> List.tryFind (fun childIndex -> fst nodeArray.[childIndex] = 0)
                            |> Option.defaultValue nodeArray.Length

                        let ancestry = ResizeArray<PackageId>()
                        let targets = ResizeArray<PackageId>()

                        for nodeIndex in rootIndex .. subtreeEnd - 1 do
                            let depth, package = nodeArray.[nodeIndex]

                            while ancestry.Count > depth do
                                ancestry.RemoveAt(ancestry.Count - 1)

                            if
                                String.Equals(
                                    package.packageId,
                                    targetPackageId,
                                    StringComparison.OrdinalIgnoreCase
                                )
                                && not (targets.Contains(package))
                            then
                                targets.Add(package)

                                for framework in frameworks do
                                    results.Add
                                        {
                                            framework = framework
                                            projectPath = projectPath
                                            package = package
                                            inheritance = project :: List.ofSeq ancestry
                                        }

                            ancestry.Add(package)

            nodes.Clear()

        let projectPattern = System.Text.RegularExpressions.Regex("^Project '([^']+)'")

        let targetPattern =
            System.Text.RegularExpressions.Regex(
                "for '([^']+)'",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase
            )

        let wrappedTargetPattern =
            System.Text.RegularExpressions.Regex("^\\s*'([^']+)'\\s*:")

        let packagePattern =
            System.Text.RegularExpressions.Regex(
                "^[\\s│]*(?:├──|└──)\\s+([^@]+?)(?:@([^\\s(]+)(?:\\s+\\([^)]*\\))?|\\s+\\(v([^)]+)\\))?\\s*$"
            )

        let sourceLines = output.Split([| '\r'; '\n' |], StringSplitOptions.RemoveEmptyEntries)
        let headerNormalizedLines = ResizeArray<string>()
        let mutable sourceLineIndex = 0

        while sourceLineIndex < sourceLines.Length do
            let line = sourceLines.[sourceLineIndex]
            let isWrappedProjectHeader =
                line.TrimEnd().EndsWith("has the following dependency", StringComparison.Ordinal)

            if
                isWrappedProjectHeader
                && sourceLineIndex + 1 < sourceLines.Length
                && sourceLines.[sourceLineIndex + 1].TrimStart().StartsWith("graph(s) for", StringComparison.Ordinal)
            then
                headerNormalizedLines.Add(line.TrimEnd() + " " + sourceLines.[sourceLineIndex + 1].Trim())
                sourceLineIndex <- sourceLineIndex + 2
            else
                headerNormalizedLines.Add(line)
                sourceLineIndex <- sourceLineIndex + 1

        let normalizedLines = ResizeArray<string>()
        let mutable pendingPackageLine: string option = None

        let flushPendingPackageLine () =
            match pendingPackageLine with
            | Some line -> normalizedLines.Add(line)
            | None -> ()

            pendingPackageLine <- None

        for line in headerNormalizedLines do
            let trimmed = line.Trim()
            let isPackageLine = packagePattern.IsMatch(line)
            let isStructuralLine =
                projectPattern.IsMatch(line)
                || wrappedTargetPattern.IsMatch(line)
                || (trimmed.StartsWith("[") && trimmed.EndsWith("]"))

            if isPackageLine then
                flushPendingPackageLine ()
                pendingPackageLine <- Some line
            elif
                pendingPackageLine.IsSome
                && not isStructuralLine
                && line.Length > 0
                && (Char.IsWhiteSpace(line.[0]) || line.[0] = '│')
            then
                let continuation = System.Text.RegularExpressions.Regex.Replace(line, "^[\\s│]+", "")

                if continuation <> "" then
                    let separator = if continuation.StartsWith("(") then " " else ""
                    pendingPackageLine <- Some(pendingPackageLine.Value + separator + continuation)
            else
                flushPendingPackageLine ()
                normalizedLines.Add(line)

        flushPendingPackageLine ()

        for line in normalizedLines do
            let projectMatch = projectPattern.Match(line)

            if projectMatch.Success then
                flushNodes ()
                frameworks.Clear()
                projectPath <- projectMatch.Groups.[1].Value
                let targetMatch = targetPattern.Match(line)

                targetPackageId <-
                    if targetMatch.Success then
                        targetMatch.Groups.[1].Value
                    else
                        ""

                inDependencyGraph <-
                    line.Contains("has the following dependency graph(s) for", StringComparison.Ordinal)
            elif inDependencyGraph then
                let trimmed = line.Trim()
                let wrappedTargetMatch = wrappedTargetPattern.Match(line)

                if targetPackageId = "" && wrappedTargetMatch.Success then
                    targetPackageId <- wrappedTargetMatch.Groups.[1].Value

                if trimmed.StartsWith("[") && trimmed.EndsWith("]") then
                    if nodes.Count > 0 then
                        flushNodes ()
                        frameworks.Clear()

                    frameworks.Add(trimmed.Substring(1, trimmed.Length - 2))
                else
                    let packageMatch = packagePattern.Match(line)

                    if packageMatch.Success then
                        let markerIndex = line.IndexOfAny([| '├'; '└' |])
                        let depth = max 0 ((markerIndex - 2) / 4)

                        let version =
                            if packageMatch.Groups.[2].Success then
                                packageMatch.Groups.[2].Value
                            else
                                packageMatch.Groups.[3].Value

                        nodes.Add(
                            depth,
                            {
                                packageId = packageMatch.Groups.[1].Value
                                packageVersion = version
                            }
                        )

        flushNodes ()
        results |> List.ofSeq

    let parseError (parseable: string) (ex: Exception) =
        match
            parseable.Split(Environment.NewLine)
            |> Seq.filter (fun s -> s.StartsWith("error:"))
            |> Array.ofSeq
        with
        | [||] -> ex.Message
        | xs -> xs |> String.joinLines

    let parseVulnerabilities json =

        try
            let r = ScaVulnerabilityData.Parse(json)

            let topLevelVuls =
                r.Projects
                |> Seq.collect (fun p ->
                    p.Frameworks
                    |> Seq.collect (fun f ->
                        f.TopLevelPackages
                        |> Seq.collect (fun tp ->
                            tp.Vulnerabilities
                            |> Seq.map (fun v ->
                                {
                                    ScaHit.projectPath = System.IO.Path.GetFullPath(p.Path)
                                    kind = ScaHitKind.Vulnerability
                                    framework = f.Framework
                                    packageId = tp.Id
                                    resolvedVersion = tp.ResolvedVersion
                                    severity = v.Severity
                                    reasons = [||]
                                    suggestedReplacement = ""
                                    alternativePackageId = ""
                                    metadata = None
                                    advisoryUri = v.Advisoryurl
                                }))))

            let topLevelDeprecations =
                r.Projects
                |> Seq.collect (fun p ->
                    p.Frameworks
                    |> Seq.collect (fun f ->
                        f.TopLevelPackages
                        |> Seq.filter (fun tp -> tp.DeprecationReasons |> Array.isEmpty |> not)
                        |> Seq.map (fun tp ->
                            {
                                ScaHit.projectPath = System.IO.Path.GetFullPath(p.Path)
                                kind = ScaHitKind.Deprecated
                                framework = f.Framework
                                packageId = tp.Id
                                resolvedVersion = tp.ResolvedVersion
                                severity = ""
                                suggestedReplacement =
                                    match tp.AlternativePackage with
                                    | Some ap -> sprintf "%s %s" ap.Id ap.VersionRange
                                    | None -> ""
                                alternativePackageId =
                                    match tp.AlternativePackage with
                                    | Some ap -> ap.Id
                                    | None -> ""
                                reasons = tp.DeprecationReasons |> Array.ofSeq
                                metadata = None
                                advisoryUri = ""
                            })))

            let transitiveVuls =
                r.Projects
                |> Seq.collect (fun p ->
                    p.Frameworks
                    |> Seq.collect (fun f ->
                        f.TransitivePackages
                        |> Seq.collect (fun tp ->
                            tp.Vulnerabilities
                            |> Seq.map (fun v ->
                                {
                                    ScaHit.projectPath = System.IO.Path.GetFullPath(p.Path)
                                    kind = ScaHitKind.VulnerabilityTransitive
                                    framework = f.Framework
                                    packageId = tp.Id
                                    resolvedVersion = tp.ResolvedVersion
                                    severity = v.Severity
                                    reasons = [||]
                                    suggestedReplacement = ""
                                    alternativePackageId = ""
                                    metadata = None
                                    advisoryUri = v.Advisoryurl
                                }))))

            let hits =
                topLevelDeprecations
                |> Seq.append transitiveVuls
                |> Seq.append topLevelVuls
                |> List.ofSeq

            Choice1Of2 hits
        with ex ->
            parseError json ex |> Choice2Of2

    let parsePackageTree json =

        try
            let r = ScaPackageTreeData.Parse(json)

            let topLevelVuls =
                r.Projects
                |> Seq.collect (fun p ->
                    p.Frameworks
                    |> Seq.collect (fun f ->
                        f.TopLevelPackages
                        |> Seq.map (fun tp ->

                            {
                                ScaHit.projectPath = System.IO.Path.GetFullPath(p.Path)
                                kind = ScaHitKind.Dependency
                                framework = f.Framework
                                packageId = tp.Id
                                resolvedVersion = tp.ResolvedVersion
                                severity = ""
                                reasons =
                                    match tp.LatestVersion with
                                    | Some _ -> [| "Upgrade available" |]
                                    | _ -> [||]
                                suggestedReplacement = tp.LatestVersion |> Option.defaultValue ""
                                alternativePackageId = ""
                                metadata = None
                                advisoryUri = ""
                            })))

            let transitiveVuls =
                r.Projects
                |> Seq.collect (fun p ->
                    p.Frameworks
                    |> Seq.collect (fun f ->
                        f.TransitivePackages
                        |> Seq.map (fun tp ->
                            {
                                ScaHit.projectPath = System.IO.Path.GetFullPath(p.Path)
                                kind = ScaHitKind.DependencyTransitive
                                framework = f.Framework
                                packageId = tp.Id
                                resolvedVersion = tp.ResolvedVersion
                                severity = ""
                                reasons = [||]
                                suggestedReplacement = ""
                                alternativePackageId = ""
                                metadata = None
                                advisoryUri = ""
                            })))

            let hits = transitiveVuls |> Seq.append topLevelVuls |> List.ofSeq

            Choice1Of2 hits
        with ex ->
            Choice2Of2("An error occurred parsing results." + Environment.NewLine)

module DotNetArgs =

    let private commandArgs vulnerable deprecated outdated includeTransitive path =
        sprintf
            "%s %s %s %s"
            (sprintf "list %s package" path)
            (match (vulnerable, deprecated, outdated) with
             | (true, _, _) -> "--vulnerable"
             | (_, true, _) -> "--deprecated"
             | (_, _, true) -> "--outdated"
             | (false, false, false) -> "")
            (match includeTransitive with
             | true -> "--include-transitive"
             | _ -> "")
            "--format json --output-version 1"

    let scanVulnerabilities = commandArgs true false false

    let scanDeprecations = commandArgs false true false

    let scanDependencies = commandArgs false false false

    let scanOutdated = commandArgs false false true false

    let restoreArgs projectPath =
        projectPath |> Io.fullPath |> sprintf "restore %s -nowarn:NU1510 -nowarn:NU1903"

    let scanArgs (context: DotNetScanContext) =
        let projPath = context.projectPath |> Io.fullPath

        [|
            if context.includeVulnerabilities then
                yield (projPath |> scanVulnerabilities context.includeTransitives, DotNetParsing.parseVulnerabilities)
            if context.includeDeprecations then
                yield (projPath |> scanDeprecations context.includeTransitives, DotNetParsing.parseVulnerabilities)
            if context.includeDependencies then
                yield (projPath |> scanDependencies context.includeTransitives, DotNetParsing.parsePackageTree)
            if context.includeOutdated then
                yield (scanOutdated projPath, DotNetParsing.parsePackageTree)
        |]

    let findArgs (context: ApplicationContext) =
        sprintf "nuget why %s %s" (Io.fullPath context.options.projectPath) (Seq.head context.options.includePackages)

module DotNet =

    let restore (context: ApplicationContext) =
        if context.options.suppressRestore then
            Choice1Of2 false
        else
            context.services.trace "Restoring packages..."

            let runRestoreProcParse run proc =
                proc
                |> run
                |> (function
                | Choice2Of2 error -> Choice2Of2 error
                | _ -> Choice1Of2 true)

            context.options.projectPath
            |> DotNetArgs.restoreArgs
            |> Process.createProcess
            |> runRestoreProcParse (Process.run context.services.trace)

    let scan (context: DotNetScanContext) =
        context.services.trace "Scanning..."

        DotNetArgs.scanArgs context
        |> Array.map (fun (args, parser) -> (Process.createProcess args, parser))
        |> Array.map (fun (proc, parser) ->
            match proc |> (Process.run context.services.trace) with
            | Choice1Of2 json -> parser json
            | Choice2Of2 x -> Choice2Of2 x)

    let find (context: ApplicationContext) =
        context.services.trace "Finding..."

        let runProcParse run proc =
            proc
            |> run
            |> (function
            | Choice2Of2 error -> Choice2Of2 error
            | Choice1Of2 x -> x |> DotNetParsing.parsePackagePath |> Choice1Of2)

        DotNetArgs.findArgs context
        |> Process.createProcess
        |> runProcParse (Process.run context.services.trace)

    let getErrors procResults =
        procResults
        |> Seq.map (function
            | Choice2Of2 x -> x
            | _ -> "")
        |> Seq.filter String.isNotEmpty
        |> Seq.distinct

    let private liftHits procResults =
        procResults
        |> Seq.collect (function
            | Choice1Of2 xs -> xs
            | _ -> [])
        |> List.ofSeq

    let private sortHits (hits: seq<ScaHit>) =
        hits
        |> Seq.sortBy (fun h ->
            ((match h.kind with
              | ScaHitKind.Vulnerability -> 0
              | ScaHitKind.Dependency -> 1
              | ScaHitKind.VulnerabilityTransitive -> 2
              | ScaHitKind.Deprecated -> 3
              | ScaHitKind.DependencyTransitive -> 4
              | x -> failwith $"Unrecognised value {x}"),
             h.framework,
             h.packageId))

    let getHits x = x |> liftHits |> sortHits |> List.ofSeq

    let enrichHits context (results: ApplicationScanResults) =
        task {
            if context.options.fetchMetadata then
                context.services.trace "Fetching package metadata..."
                let! hits = ScaModels.enrichMetadata context.services.nuget results.hits

                return { results with hits = hits }
            else
                return results
        }
