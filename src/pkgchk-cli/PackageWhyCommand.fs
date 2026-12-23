namespace pkgchk

open System
open System.Diagnostics.CodeAnalysis
open Spectre.Console
open Spectre.Console.Cli
open Tk.Nuget

[<ExcludeFromCodeCoverage>]
type PackageWhyCommand(nuget: INugetClient) =
    inherit AsyncCommand<PackageWhyCommandSettings>()

    let consoleTable (results: PackagePath list) =
        seq {
            match results with
            | [] -> Console.noscanHeadlineTable ()
            | hits -> Console.packageInheritenceTable hits            
        }
        
    let appContext (settings: PackageWhyCommandSettings) =
        let context = Context.wtfContext (nuget, settings)

        { context with
            options = Context.loadApplyConfig context.options
        }

    let dotnetContext (context: ApplicationContext) =
        {
            DotNetScanContext.services = context.services
            projectPath = context.options.projectPath
            includeVulnerabilities = false
            includeTransitives = true
            includeDeprecations = false
            includeDependencies = true
            includeOutdated = false
        }

    override _.ExecuteAsync(context, settings, cancellationToken) = 
        task {
            let context = settings |> appContext

            if context.options.suppressBanner |> not then
                CliCommands.renderBanner nuget

            Context.trace context |> ignore

            // first restore to ensure an assets file
            match DotNet.restore context with
            | Choice2Of2 error -> return error |> CliCommands.returnError
            | _ ->
                let scanResults = context |> dotnetContext |> DotNet.scan

                context.services.trace "Analysing results..."
                let errors = DotNet.getErrors scanResults

                if Seq.isEmpty errors |> not then
                    return errors |> String.joinLines |> CliCommands.returnError
                else
                    return
                        match DotNet.find context with
                        | Choice2Of2 error -> 
                            CliCommands.returnError error                            
                        | Choice1Of2 results ->
                            results |> consoleTable |> CliCommands.renderTables
                            CliCommands.returnCode true                            
        }