namespace pkgchk

open System.Diagnostics.CodeAnalysis
open Spectre.Console.Cli


[<ExcludeFromCodeCoverage>]
module Program =

    let console = Spectre.Console.AnsiConsole.MarkupLine

    [<EntryPoint>]
    let main argv =
        System.Console.OutputEncoding <- System.Text.Encoding.UTF8
        let svcs = App.spectreServices ()

        let app = CommandApp(svcs)

        app.Configure(fun c ->
            c
                .SetApplicationName(App.packageId)
                .SetApplicationVersion(App.version () |> Option.defaultValue "")
                .PropagateExceptions()
                .UseStrictParsing()
                .ValidateExamples()
                .TrimTrailingPeriods(false)
            |> ignore

            c
                .AddCommand<PackageScanCommand>("scan")
                .WithDescription("Check project dependency packages for vulnerabilities and deprecations.")
            |> ignore

            c.AddCommand<PackageListCommand>("list").WithDescription("List project dependency packages.")
            |> ignore

            c.AddCommand<PackageUpgradeCommand>("upgrades").WithDescription("Find package upgrades.")
            |> ignore

            c.AddCommand<PackageLicenceCommand>("licences").WithDescription("Scan package licences.")
            |> ignore

            c.AddCommand<NugetLookupCommand>("lookup").WithDescription("Look up a package's details.")
            |> ignore

            c.AddCommand<PackageWhyCommand>("wtf").WithDescription("EXPERIMENTAL: Where to find a package in dependency trees.")
            |> ignore)

        try
            app.Run(argv)
        with ex ->
            ex.Message |> String.escapeMarkup |> Console.error |> console
            ReturnCodes.sysError
