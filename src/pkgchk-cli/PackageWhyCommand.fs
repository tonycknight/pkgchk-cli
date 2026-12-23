namespace pkgchk

open System
open System.Diagnostics.CodeAnalysis
open Spectre.Console
open Spectre.Console.Cli
open Tk.Nuget

[<ExcludeFromCodeCoverage>]
type PackageWhyCommand(nuget: INugetClient) =
    inherit AsyncCommand<PackageWhyCommandSettings>()

    let genMarkdownReport (context: ApplicationContext, results: ApplicationScanResults, imageUri) =
        results.hits |> Markdown.generateList // TODO: need a different report

    let genReports (context: ApplicationContext, results: ApplicationScanResults, imageUri) =
        let ctx =
            {
                ReportGenerationContext.app = context
                results = results
                reportName = "pkgchk-wtf"
                imageUri = imageUri
                genMarkdown = genMarkdownReport
                genJson = ReportGeneration.jsonReport
            }

        ReportGeneration.reports ctx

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

            // TODO: need to restore first, to ensure an assets file exists
            match DotNet.restore context with
            | Choice2Of2 error -> return error |> CliCommands.returnError
            | _ ->
                let scanResults = context |> dotnetContext |> DotNet.scan

                context.services.trace "Analysing results..."
                let errors = DotNet.getErrors scanResults

                if Seq.isEmpty errors |> not then
                    return errors |> String.joinLines |> CliCommands.returnError
                else
                    // TODO: run the command
                    let r = DotNet.find context
                    
                    // TODO: render if no error

                    return CliCommands.returnCode true
        }