open System
open Fake.Core
open Fake.DotNet
open Fake.Tools
open Fake.IO
open Fake.IO.FileSystemOperators
open Fake.IO.Globbing.Operators
open Fake.Core.TargetOperators
open Fake.Api
open Fake.BuildServer
open Argu

let environVarAsBoolOrDefault varName defaultValue =
    let truthyConsts = [
        "1"
        "Y"
        "YES"
        "T"
        "TRUE"
    ]

    try
        let envvar = (Environment.environVar varName).ToUpper()

        truthyConsts
        |> List.exists ((=) envvar)
    with _ ->
        defaultValue

//-----------------------------------------------------------------------------
// Metadata and Configuration
//-----------------------------------------------------------------------------

let rootDirectory =
    __SOURCE_DIRECTORY__
    </> ".."

let productName = "IcedTasks"

let sln =
    rootDirectory
    </> "IcedTasks.slnx"

let srcGlob =
    rootDirectory
    </> "src/**/*.??proj"

let testsGlob =
    rootDirectory
    </> "tests/**/*.??proj"

let srcAndTest =
    !!srcGlob
    ++ testsGlob

let distDir =
    rootDirectory
    </> "dist"

let distGlob =
    distDir
    </> "*.nupkg"

let docsDir =
    rootDirectory
    </> "docs"

let docsSrcDir =
    rootDirectory
    </> "docsSrc"

let docsToolDir =
    rootDirectory
    </> "docsTool"

let temp =
    rootDirectory
    </> "temp"

let watchDocsDir =
    temp
    </> "watch-docs"

let gitOwner = "TheAngryByrd"
let gitRepoName = "IcedTasks"

let gitHubRepoUrl = sprintf "https://github.com/%s/%s/" gitOwner gitRepoName

let documentationUrl = "https://www.jimmybyrd.me/IcedTasks/"

let releaseBranch = "master"
let readme = "README.md"
let changelogFile = "CHANGELOG.md"

let tagFromVersionNumber versionNumber = sprintf "v%s" versionNumber

let READMElink = Uri(Uri(gitHubRepoUrl), $"blob/{releaseBranch}/{readme}")
let CHANGELOGlink = Uri(Uri(gitHubRepoUrl), $"blob/{releaseBranch}/{changelogFile}")

let changelogPath =
    rootDirectory
    </> changelogFile

let changelog = Fake.Core.Changelog.load changelogPath

let mutable latestEntry =
    if Seq.isEmpty changelog.Entries then
        Changelog.ChangelogEntry.New("0.0.1", "0.0.1-alpha.1", Some DateTime.Today, None, [], false)
    else
        changelog.LatestEntry

let mutable changelogBackupFilename = ""

let publishUrl = "https://www.nuget.org"

let docsSiteBaseUrl = sprintf "https://%s.github.io/%s" gitOwner gitRepoName

let githubToken = Environment.environVarOrNone "GITHUB_TOKEN"

let nugetToken = Environment.environVarOrNone "NUGET_TOKEN"

//-----------------------------------------------------------------------------
// Helpers
//-----------------------------------------------------------------------------


let isRelease (targets: Target list) =
    targets
    |> Seq.map (fun t -> t.Name)
    |> Seq.exists ((=) "Publish")

let invokeAsync f = async { f () }

let configuration (targets: Target list) =
    let defaultVal = if isRelease targets then "Release" else "Debug"

    match Environment.environVarOrDefault "CONFIGURATION" defaultVal with
    | "Debug" -> DotNet.BuildConfiguration.Debug
    | "Release" -> DotNet.BuildConfiguration.Release
    | config -> DotNet.BuildConfiguration.Custom config

let failOnBadExitAndPrint (p: ProcessResult) =
    if
        p.ExitCode
        <> 0
    then
        p.Errors
        |> Seq.iter Trace.traceError

        failwithf "failed with exitcode %d" p.ExitCode


let isCI = lazy (environVarAsBoolOrDefault "CI" false)

// CI Servers can have bizarre failures that have nothing to do with your code
let rec retryIfInCI times fn =
    match isCI.Value with
    | true ->
        if times > 1 then
            try
                fn ()
            with _ ->
                retryIfInCI (times - 1) fn
        else
            fn ()
    | _ -> fn ()

let isReleaseBranchCheck () =
    if
        Git.Information.getBranchName ""
        <> releaseBranch
    then
        failwithf "Not on %s.  If you want to release please switch to this branch." releaseBranch

module dotnet =
    let watch cmdParam program args =
        DotNet.exec cmdParam (sprintf "watch %s" program) args

    let run cmdParam args = DotNet.exec cmdParam "run" args

    let tool optionConfig command args =
        DotNet.exec optionConfig (sprintf "%s" command) args
        |> failOnBadExitAndPrint

    let reportGenerator optionConfig args =
        tool optionConfig "reportGenerator" args

    let fsharpAnalyzer optionConfig args =
        tool optionConfig "fsharp-analyzers" args

    let fantomas args = DotNet.exec id "fantomas" args

module FSharpAnalyzers =
    type Arguments =
        | Project of string
        | Analyzers_Path of string
        | Fail_On_Warnings of string list
        | Ignore_Files of string list
        | Verbose

        interface IArgParserTemplate with
            member s.Usage = ""


module DocsTool =
    let quoted s = $"\"%s{s}\""

    let fsDocsDotnetOptions (o: DotNet.Options) = {
        o with
            WorkingDirectory = rootDirectory
    }

    let fsDocsBuildParams configuration (p: Fsdocs.BuildCommandParams) = {
        p with
            Clean = Some true
            Input = Some(quoted docsSrcDir)
            Output = Some(quoted docsDir)
            Eval = Some true
            Projects = Some(Seq.map quoted (!!srcGlob))
            Properties = Some($"Configuration=%s{configuration}")
            Parameters =
                Some [
                    // https://fsprojects.github.io/FSharp.Formatting/content.html#Templates-and-Substitutions
                    "root", quoted documentationUrl
                    "fsdocs-collection-name", quoted productName
                    "fsdocs-repository-branch", quoted releaseBranch
                    "fsdocs-repository-link", quoted gitHubRepoUrl
                    "fsdocs-package-version", quoted latestEntry.NuGetVersion
                    "fsdocs-readme-link", quoted (READMElink.ToString())
                    "fsdocs-release-notes-link", quoted (CHANGELOGlink.ToString())
                ]
            Strict = Some true
    }


    let cleanDocsCache () = Fsdocs.cleanCache rootDirectory

    let build (configuration) =
        Fsdocs.build fsDocsDotnetOptions (fsDocsBuildParams configuration)

    let watch (configuration) =
        let buildParams bp =
            let bp =
                Option.defaultValue Fsdocs.BuildCommandParams.Default bp
                |> fsDocsBuildParams configuration

            {
                bp with
                    Output = Some watchDocsDir
                    Strict = None
            }

        Fsdocs.watch
            fsDocsDotnetOptions
            (fun p -> {
                p with
                    BuildCommandParams = Some(buildParams p.BuildCommandParams)
            })

let allReleaseChecks () =
    isReleaseBranchCheck ()
    Changelog.failOnEmptyChangelog latestEntry


let isOnCI () =
    if not isCI.Value then
        failwith "Not on CI. If you want to publish, please use CI."

// github actions are terrible and will cancel runner operations if using too much CPU
// https://github.com/actions/runner-images/discussions/7188#discussioncomment-6672934
let maxCpuCount =
    lazy
        (if isCI.Value then
             let cores =
                 max
                     (float Environment.ProcessorCount
                      / 2.0
                      |> floor
                      |> int)
                     1

             Some(Some cores)
         else
             None)

/// MaxCpu not used on unix https://github.com/fsprojects/FAKE/blob/82e38df01e4b31e5daa3623abff57e6462430395/src/app/Fake.DotNet.MSBuild/MSBuild.fs#L858-L861
let maxCpuMsBuild =
    lazy
        (match maxCpuCount.Value with
         | None -> ""
         | Some None -> "/m"
         | Some(Some x) -> $"/m:%d{x}")

let allPublishChecks () =
    isOnCI ()
    Changelog.failOnEmptyChangelog latestEntry

//-----------------------------------------------------------------------------
// Target Implementations
//-----------------------------------------------------------------------------

let clean _ =
    [
        "bin"
        "temp"
        distDir
    ]
    |> Shell.cleanDirs

    !!srcGlob
    ++ testsGlob
    |> Seq.collect (fun p ->
        [
            "bin"
            "obj"
        ]
        |> Seq.map (fun sp ->
            IO.Path.GetDirectoryName p
            </> sp
        )
    )
    |> Shell.cleanDirs


let dotnetRestore _ =
    [ sln ]
    |> Seq.map (fun dir -> fun () -> DotNet.restore id dir)
    |> Seq.iter (retryIfInCI 10)

let updateChangelog ctx =
    latestEntry <- Changelog.updateChangelog changelogPath changelog gitHubRepoUrl ctx

let revertChangelog _ =
    if String.isNotNullOrEmpty changelogBackupFilename then
        changelogBackupFilename
        |> Shell.copyFile changelogPath

let deleteChangelogBackupFile _ =
    if String.isNotNullOrEmpty changelogBackupFilename then
        Shell.rm changelogBackupFilename

let dotnetBuild ctx =

    let args = [ maxCpuMsBuild.Value ]

    DotNet.build
        (fun c -> {
            c with
                Common =
                    c.Common
                    |> DotNet.Options.withAdditionalArgs args
                Configuration = configuration (ctx.Context.AllExecutingTargets)
                NoRestore = true
                MSBuildParams = {
                    c.MSBuildParams with
                        Properties = [ "PackageVersion", latestEntry.NuGetVersion ]
                }

        })
        sln

let fsharpAnalyzers _ =
    let argParser =
        ArgumentParser.Create<FSharpAnalyzers.Arguments>(programName = "fsharp-analyzers")

    !!srcGlob
    |> Seq.iter (fun proj ->
        let args =
            [
                FSharpAnalyzers.Analyzers_Path(
                    rootDirectory
                    </> "packages/analyzers"
                )
                FSharpAnalyzers.Arguments.Project proj
                FSharpAnalyzers.Arguments.Fail_On_Warnings [ "BDH0002" ]
                FSharpAnalyzers.Arguments.Ignore_Files [ "*AssemblyInfo.fs" ]
                FSharpAnalyzers.Verbose
            ]
            |> argParser.PrintCommandLineArgumentsFlat

        dotnet.fsharpAnalyzer id args
    )

let dotnetTest ctx =

    let args = [ maxCpuMsBuild.Value ]

    DotNet.test
        (fun c ->

            {
                c with
                    Common =
                        c.Common
                        |> DotNet.Options.withAdditionalArgs args
                    Configuration = configuration (ctx.Context.AllExecutingTargets)
                    NoBuild = true
                    Logger = Some "trx;LogFilePrefix=testResults"
            })
        sln

let binaryCompatProject =
    rootDirectory
    </> "tests/IcedTasks.BinaryCompat/IcedTasks.BinaryCompat.fsproj"

let icedTasksProject =
    rootDirectory
    </> "src/IcedTasks/IcedTasks.fsproj"

// Both fixture target frameworks compile against the net9.0 build of the released package.
// A consumer that upgrades the package then loads the library build that NuGet selects for its target framework.
let binaryCompatBuilds = [
    "net10.0", "net10.0"
    "net11.0", "net11.0"
]

// The case names that tests/IcedTasks.BinaryCompat/Program.fs prints, in order.
let binaryCompatCases = [
    "coldTask"
    "backgroundColdTask"
    "cancellableTask"
    "backgroundCancellableTask"
    "cancellableTask cancelled"
    "cancellableValueTask"
    "cancellableValueTask cancelled"
    "cancellablePoolingValueTask"
    "valueTask"
    "poolingValueTask"
    "unit builders"
    "asyncEx"
    "parallelAsync"
    "parallelAsyncUsingStartChild"
    "ColdTask.map"
    "CancellableTask.map"
    "Async.AwaitCancellableTask"
    "ValueTask.map"
    "task polyfill"
    "backgroundTask polyfill"
]

let configurationName config =
    match config with
    | DotNet.BuildConfiguration.Debug -> "Debug"
    | DotNet.BuildConfiguration.Release -> "Release"
    | DotNet.BuildConfiguration.Custom name -> name

let frameworkName (targetFramework: string) =
    $".NETCoreApp,Version=v{targetFramework.Substring 3}"

let binaryCompat ctx =
    let config = configuration ctx.Context.AllExecutingTargets
    let libraryConfig = configurationName config

    let withCpuLimit (o: DotNet.Options) =
        DotNet.Options.withAdditionalArgs [ maxCpuMsBuild.Value ] o

    let packageVersion =
        Xml.Linq.XDocument
            .Load(binaryCompatProject)
            .Descendants(Xml.Linq.XName.Get "PackageReference")
        |> Seq.find (fun e -> e.Attribute(Xml.Linq.XName.Get "Include").Value = productName)
        |> fun e -> e.Attribute(Xml.Linq.XName.Get "VersionOverride").Value

    let packageAssemblyVersion = Version $"{packageVersion.Split('-')[0]}.0"

    DotNet.build
        (fun c -> {
            c with
                Common = withCpuLimit c.Common
                Configuration = config
                MSBuildParams = {
                    c.MSBuildParams with
                        Properties = [ "PackageVersion", latestEntry.NuGetVersion ]
                }
        })
        icedTasksProject

    retryIfInCI
        10
        (fun () ->
            DotNet.restore
                (fun c -> {
                    c with
                        Common = withCpuLimit c.Common
                })
                binaryCompatProject
        )

    let pathComparison =
        if OperatingSystem.IsWindows() then
            StringComparison.OrdinalIgnoreCase
        else
            StringComparison.Ordinal

    let lines (text: string) =
        use reader = new IO.StringReader(text)

        List.unfold
            (fun () ->
                match reader.ReadLine() with
                | null -> None
                | line -> Some(line, ())
            )
            ()

    // DotNet.exec in FAKE 6.1.3 adds stdout and stderr lines to one List<T> from two threads, which can lose a line.
    let run (dir: string) =
        let result =
            CreateProcess.fromRawCommand (DotNet.Options.Create()).DotNetCliPath [
                "IcedTasks.BinaryCompat.dll"
            ]
            |> CreateProcess.withWorkingDirectory dir
            |> CreateProcess.withTimeout (TimeSpan.FromMinutes 5.)
            |> CreateProcess.redirectOutput
            |> Proc.run

        ProcessResult.New result.ExitCode [
            yield!
                lines result.Result.Output
                |> List.map ConsoleMessage.CreateOut
            yield!
                lines result.Result.Error
                |> List.map ConsoleMessage.CreateError
        ]

    let fail what (result: ProcessResult) =
        failwithf
            "%s%sstdout:%s%s%sstderr:%s%s"
            what
            Environment.NewLine
            Environment.NewLine
            (String.concat Environment.NewLine result.Messages)
            Environment.NewLine
            Environment.NewLine
            (String.concat Environment.NewLine result.Errors)

    let check
        what
        (result: ProcessResult)
        (version: Version)
        (libraryFramework: string)
        (dir: string)
        =
        if
            result.ExitCode
            <> 0
        then
            fail $"{what} failed with exit code {result.ExitCode}." result

        let assemblyPath =
            IO.Path.GetFullPath(
                dir
                </> "IcedTasks.dll"
            )

        let loaded =
            $"IcedTasks {version} {frameworkName libraryFramework} from {assemblyPath}"

        if
            not (
                result.Errors
                |> List.exists (fun line -> String.Equals(line, loaded, pathComparison))
            )
        then
            fail $"{what} did not load the expected assembly: {loaded}" result

        let cases =
            result.Messages
            |> List.map (fun line ->
                match line.Split('=', 2) with
                | [| name; value |] when
                    value
                    <> ""
                    ->
                    Some name
                | _ -> None
            )

        if List.contains None cases then
            fail $"{what} printed a line that is not a name=value result." result

        let names = List.choose id cases

        if
            names
            <> binaryCompatCases
        then
            fail $"{what} did not print the expected cases: %A{binaryCompatCases}" result

    for fixtureConfig in
        [
            DotNet.BuildConfiguration.Debug
            DotNet.BuildConfiguration.Release
        ] do
        let fixtureName = configurationName fixtureConfig

        DotNet.build
            (fun c -> {
                c with
                    Common = withCpuLimit c.Common
                    Configuration = fixtureConfig
                    NoRestore = true
            })
            binaryCompatProject

        for appFramework, libraryFramework in binaryCompatBuilds do
            let packageRun =
                rootDirectory
                </> "tests/IcedTasks.BinaryCompat/bin"
                </> fixtureName
                </> appFramework

            let currentRun =
                rootDirectory
                </> "temp/binary-compat"
                </> libraryConfig
                </> fixtureName
                </> appFramework

            let currentLibrary =
                rootDirectory
                </> "src/IcedTasks/bin"
                </> libraryConfig
                </> libraryFramework
                </> "IcedTasks.dll"

            let currentVersion = Reflection.AssemblyName.GetAssemblyName(currentLibrary).Version

            if currentVersion = packageAssemblyVersion then
                failwithf
                    "%s has the version of the released package %s, so it is not the current build."
                    currentLibrary
                    packageVersion

            Shell.cleanDir currentRun
            Shell.copyDir currentRun packageRun (fun _ -> true)
            Shell.copyFile currentRun currentLibrary

            let label =
                $"The {fixtureName} {appFramework} program compiled against IcedTasks {packageVersion}"

            let expected = run packageRun

            check
                $"{label}, with IcedTasks {packageVersion},"
                expected
                (packageAssemblyVersion)
                "net9.0"
                packageRun

            let actual = run currentRun

            check
                $"{label}, with the current {libraryConfig} {libraryFramework} build,"
                actual
                currentVersion
                libraryFramework
                currentRun

            if
                actual.Messages
                <> expected.Messages
            then
                failwithf
                    "%s gives other results with the current %s build.%sWith %s:%s%s%sWith the current build:%s%s"
                    label
                    libraryFramework
                    Environment.NewLine
                    packageVersion
                    Environment.NewLine
                    (String.concat Environment.NewLine expected.Messages)
                    Environment.NewLine
                    Environment.NewLine
                    (String.concat Environment.NewLine actual.Messages)

            Trace.logfn
                "Binary compatibility: %s %s program, IcedTasks %s replaced by the current %s %s build, %d results equal"
                fixtureName
                appFramework
                packageVersion
                libraryConfig
                libraryFramework
                actual.Messages.Length

let analyzerConsumerDir =
    rootDirectory
    </> "tests/IcedTasks.Analyzers.Consumer"

let analyzerConsumerProject =
    analyzerConsumerDir
    </> "IcedTasks.Analyzers.Consumer.fsproj"

let watchTests _ =
    !!testsGlob
    -- binaryCompatProject
    -- analyzerConsumerProject
    |> Seq.map (fun proj ->
        fun () ->
            dotnet.watch
                (fun opt ->
                    opt
                    |> DotNet.Options.withWorkingDirectory (IO.Path.GetDirectoryName proj)
                    |> DotNet.Options.withVerbosity (Some DotNet.Verbosity.Quiet)
                )
                "test"
                ""
            |> ignore
    )
    |> Seq.iter (
        invokeAsync
        >> Async.Catch
        >> Async.Ignore
        >> Async.Start
    )

    printfn "Press Ctrl+C (or Ctrl+Break) to stop..."

    let cancelEvent =
        Console.CancelKeyPress
        |> Async.AwaitEvent
        |> Async.RunSynchronously

    cancelEvent.Cancel <- true

let generateAssemblyInfo _ =

    let (|Fsproj|Csproj|Vbproj|) (projFileName: string) =
        match projFileName with
        | f when f.EndsWith("fsproj") -> Fsproj
        | f when f.EndsWith("csproj") -> Csproj
        | f when f.EndsWith("vbproj") -> Vbproj
        | _ ->
            failwith (sprintf "Project file %s not supported. Unknown project type." projFileName)

    let releaseChannel =
        match latestEntry.SemVer.PreRelease with
        | Some pr -> pr.Name
        | _ -> "release"

    let getAssemblyInfoAttributes projectName = [
        AssemblyInfo.Title(projectName)
        AssemblyInfo.Product productName
        AssemblyInfo.Version latestEntry.AssemblyVersion
        AssemblyInfo.Metadata("ReleaseDate", latestEntry.Date.Value.ToString("o"))
        AssemblyInfo.FileVersion latestEntry.AssemblyVersion
        AssemblyInfo.InformationalVersion latestEntry.AssemblyVersion
        AssemblyInfo.Metadata("ReleaseChannel", releaseChannel)
        AssemblyInfo.Metadata("GitHash", Git.Information.getCurrentSHA1 (null))
    ]

    let getProjectDetails (projectPath: string) =
        let projectName = IO.Path.GetFileNameWithoutExtension(projectPath)

        (projectPath,
         projectName,
         IO.Path.GetDirectoryName(projectPath),
         (getAssemblyInfoAttributes projectName))

    !!srcGlob
    |> Seq.map getProjectDetails
    |> Seq.iter (fun (projFileName, _, folderName, attributes) ->
        match projFileName with
        | Fsproj ->
            AssemblyInfoFile.createFSharp
                (folderName
                 </> "AssemblyInfo.fs")
                attributes
        | Csproj ->
            AssemblyInfoFile.createCSharp
                ((folderName
                  </> "Properties")
                 </> "AssemblyInfo.cs")
                attributes
        | Vbproj ->
            AssemblyInfoFile.createVisualBasic
                ((folderName
                  </> "My Project")
                 </> "AssemblyInfo.vb")
                attributes
    )

let dotnetPack ctx =
    // Get release notes with properly-linked version number
    let releaseNotes = Changelog.mkReleaseNotes changelog latestEntry gitHubRepoUrl

    let args = [ maxCpuMsBuild.Value ]

    DotNet.pack
        (fun c -> {
            c with
                Common =
                    c.Common
                    |> DotNet.Options.withAdditionalArgs args
                Configuration = configuration (ctx.Context.AllExecutingTargets)
                OutputPath = Some distDir
                MSBuildParams = {
                    c.MSBuildParams with
                        Properties = [
                            "PackageVersion", latestEntry.NuGetVersion
                            "PackageReleaseNotes", $"{releaseNotes}"
                        ]
                }
        })
        sln

let extractAnalyzerPackage () =
    let package =
        distDir
        </> $"IcedTasks.Analyzers.{latestEntry.NuGetVersion}.nupkg"

    let extracted =
        rootDirectory
        </> "temp/analyzer-package"

    Shell.cleanDir extracted
    IO.Compression.ZipFile.ExtractToDirectory(package, extracted)

    let files =
        !!(extracted
           </> "**/*.dll")
        |> Seq.map (fun file -> IO.Path.GetRelativePath(extracted, file).Replace('\\', '/'))
        |> Seq.toList

    let expected = [ "analyzers/dotnet/fs/IcedTasks.Analyzers.dll" ]

    if
        files
        <> expected
    then
        failwith $"%s{package} contains the DLL files %A{files}. Expected %A{expected}."

    extracted
    </> "analyzers/dotnet/fs"

type AnalyzerWarning = {
    File: string
    Line: int
    Rule: string
    Name: string
    Level: string
}

// A line of a consumer file that ends with `// ICED001: name` must give one diagnostic of that rule for that name. Commas separate more than one. All other lines must give none.
let analyzerMarkers (file: string) (line: string) =
    let comment = Text.RegularExpressions.Regex.Match(line, @"//\s*(ICED.*)$")

    if not comment.Success then
        []
    else
        [
            for marker in comment.Groups[1].Value.Split ", " do
                let parts = Text.RegularExpressions.Regex.Match(marker, @"^(ICED\d{3}): (\w+)$")

                if not parts.Success then
                    failwith $"%s{file} has an incorrect marker: %s{line}"

                parts.Groups[1].Value, parts.Groups[2].Value
        ]

let analyzerLevel rule =
    match rule with
    | "ICED003" -> "note"
    | _ -> "warning"

let expectedAnalyzerWarnings runtimeAsync (file: string) =
    IO.File.ReadAllLines file
    |> Array.indexed
    |> Array.fold
        (fun (included, warnings) (index, line) ->
            match line.Trim() with
            | "#if RUNTIME_ASYNC" -> runtimeAsync, warnings
            | "#endif" -> true, warnings
            | directive when
                directive.StartsWith "#if"
                || directive.StartsWith "#el"
                ->
                failwith $"%s{file} has a directive that the test does not read: %s{directive}"
            | _ when included ->
                included,
                [
                    for rule, name in analyzerMarkers file line do
                        {
                            File = IO.Path.GetFileName file
                            Line = index + 1
                            Rule = rule
                            Name = name
                            Level = analyzerLevel rule
                        }
                ]
                @ warnings
            | _ -> included, warnings
        )
        (true, [])
    |> snd

let reportedAnalyzerWarnings (report: string) =
    use document = Text.Json.JsonDocument.Parse(IO.File.ReadAllText report)

    [
        for run in document.RootElement.GetProperty("runs").EnumerateArray() do
            for result in run.GetProperty("results").EnumerateArray() do
                let message = result.GetProperty("message").GetProperty("text").GetString()

                let location = result.GetProperty("locations").[0].GetProperty("physicalLocation")

                let file = location.GetProperty("artifactLocation").GetProperty("uri").GetString()

                {
                    File = IO.Path.GetFileName file
                    Line = location.GetProperty("region").GetProperty("startLine").GetInt32()
                    Rule = result.GetProperty("ruleId").GetString()
                    Name =
                        message.Split '\''
                        |> Array.tryItem 1
                        |> Option.defaultValue message
                    Level =
                        match result.TryGetProperty "level" with
                        | true, value -> value.GetString()
                        | _ -> "warning"
                }
    ]
    |> List.sort

let testAnalyzerPackage ctx =
    let config = configuration ctx.Context.AllExecutingTargets
    let analyzersPath = extractAnalyzerPackage ()

    let inConsumerDir (o: DotNet.Options) =
        DotNet.Options.withWorkingDirectory analyzerConsumerDir o

    retryIfInCI 10 (fun () -> dotnet.tool inConsumerDir "tool" "restore")

    retryIfInCI
        10
        (fun () ->
            DotNet.build
                (fun c -> {
                    c with
                        Common =
                            c.Common
                            |> DotNet.Options.withAdditionalArgs [ maxCpuMsBuild.Value ]
                        Configuration = config
                        MSBuildParams = {
                            c.MSBuildParams with
                                Properties = [ "PackageVersion", latestEntry.NuGetVersion ]
                        }
                })
                analyzerConsumerProject
        )

    let sources =
        !!(analyzerConsumerDir
           </> "*.fs")
        |> Seq.toList

    let analyze targetFramework =
        async {
            let report =
                rootDirectory
                </> $"temp/analyzer-%s{targetFramework}.sarif"

            Shell.rm report

            let result =
                CreateProcess.fromRawCommand (DotNet.Options.Create()).DotNetCliPath [
                    "tool"
                    "run"
                    "fsharp-analyzers"
                    "--"
                    "--project"
                    analyzerConsumerProject
                    "--property"
                    $"TargetFramework=%s{targetFramework}"
                    "--property"
                    $"Configuration=%s{configurationName config}"
                    "--analyzers-path"
                    analyzersPath
                    "--fail-on-type-errors"
                    "--report"
                    report
                ]
                |> CreateProcess.withWorkingDirectory analyzerConsumerDir
                |> CreateProcess.withTimeout (TimeSpan.FromMinutes 5.)
                |> CreateProcess.redirectOutput
                |> Proc.run

            return targetFramework, report, result
        }

    let runs =
        [
            "net10.0"
            "net11.0"
        ]
        |> List.map analyze
        |> Async.Parallel
        |> Async.RunSynchronously

    for targetFramework, report, result in runs do
        if
            result.ExitCode
            <> 0
        then
            failwith
                $"The analyzer failed on %s{targetFramework} with exit code %d{result.ExitCode}.%s{Environment.NewLine}%s{result.Result.Output}%s{result.Result.Error}"

        let expected =
            sources
            |> List.collect (expectedAnalyzerWarnings (targetFramework = "net11.0"))
            |> List.sort

        let reported = reportedAnalyzerWarnings report

        if
            reported
            <> expected
        then
            // Keeps duplicates, which List.except removes.
            let subtract other warnings =
                List.fold
                    (fun rest warning ->
                        match List.tryFindIndex ((=) warning) rest with
                        | Some index -> List.removeAt index rest
                        | None -> rest
                    )
                    warnings
                    other

            let describe title warnings = [
                for warning in warnings do
                    $"%s{title}: %s{warning.File}(%d{warning.Line}) %s{warning.Level} %s{warning.Rule} %s{warning.Name}"
            ]

            [
                $"The analyzer package gave incorrect diagnostics on %s{targetFramework}."
                yield! describe "Missing" (subtract reported expected)
                yield! describe "Unexpected" (subtract expected reported)
                $"%d{reported.Length} reported, %d{expected.Length} expected."
            ]
            |> String.concat Environment.NewLine
            |> failwith

        Trace.log
            $"Analyzer package: %d{reported.Length} expected diagnostics on %s{targetFramework}"

let publishToNuget _ =
    allPublishChecks ()

    DotNet.nugetPush
        (fun c -> {
            c with
                Common =
                    c.Common
                    |> DotNet.Options.withWorkingDirectory distDir
                    // A retry after a partial push must push only the missing package.
                    |> DotNet.Options.withAdditionalArgs [ "--skip-duplicate" ]
                PushParams = {
                    c.PushParams with
                        Source = Some publishUrl
                        ApiKey = nugetToken
                }
        })
        "*.nupkg"

    // If build fails after this point, we've pushed a release out with this version of CHANGELOG.md so we should keep it around
    Target.deactivateBuildFailure "RevertChangelog"

let gitRelease _ =
    allReleaseChecks ()

    let releaseNotesGitCommitFormat = latestEntry.ToString()

    Git.Staging.stageFile "" "CHANGELOG.md"
    |> ignore

    !!"src/**/AssemblyInfo.fs"
    |> Seq.iter (
        Git.Staging.stageFile ""
        >> ignore
    )

    Git.Commit.exec
        ""
        (sprintf "Bump version to %s\n\n%s" latestEntry.NuGetVersion releaseNotesGitCommitFormat)

    Git.Branches.push ""

    let tag = tagFromVersionNumber latestEntry.NuGetVersion

    Git.Branches.tag "" tag
    Git.Branches.pushTag "" "origin" tag

let githubRelease _ =
    allPublishChecks ()

    let token =
        match githubToken with
        | Some s -> s
        | _ ->
            failwith
                "please set the github_token environment variable to a github personal access token with repo access."

    let files = !!distGlob
    // Get release notes with properly-linked version number

    let releaseNotes = Changelog.mkReleaseNotes changelog latestEntry gitHubRepoUrl

    let isPrerelease =
        latestEntry.SemVer.PreRelease
        <> None

    GitHub.createClientWithToken token
    |> GitHub.draftNewRelease
        gitOwner
        gitRepoName
        (tagFromVersionNumber latestEntry.NuGetVersion)
        (isPrerelease)
        ([ releaseNotes ])
    |> GitHub.uploadFiles files
    |> GitHub.publishDraft
    |> Async.RunSynchronously

let formatCode _ =
    let result = dotnet.fantomas $"{rootDirectory}"

    if not result.OK then
        printfn "Errors while formatting all files: %A" result.Messages

let checkFormatCode ctx =
    if isCI.Value then
        let result = dotnet.fantomas $"{rootDirectory} --check"

        if result.ExitCode = 0 then
            Trace.log "No files need formatting"
        elif result.ExitCode = 99 then
            failwith "Some files need formatting, check output for more info"
        else
            Trace.logf "Errors while formatting: %A" result.Errors
    else
        formatCode ctx

let cleanDocsCache _ = DocsTool.cleanDocsCache ()

let generateSdkReferences () =
    dotnet.tool id "fsi" "generate-sdk-references.fsx"

let buildDocs ctx =
    generateSdkReferences ()
    let configuration = configuration (ctx.Context.AllExecutingTargets)
    DocsTool.build (string configuration)

let watchDocs ctx =
    generateSdkReferences ()
    let configuration = configuration (ctx.Context.AllExecutingTargets)
    DocsTool.watch (string configuration)


let initTargets () =
    BuildServer.install [ GitHubActions.Installer ]

    /// Defines a dependency - y is dependent on x. Finishes the chain.
    let (==>!) x y =
        x ==> y
        |> ignore

    /// Defines a soft dependency. x must run before y, if it is present, but y does not require x to be run. Finishes the chain.
    let (?=>!) x y =
        x ?=> y
        |> ignore
    //-----------------------------------------------------------------------------
    // Hide Secrets in Logger
    //-----------------------------------------------------------------------------
    Option.iter (TraceSecrets.register "<GITHUB_TOKEN>") githubToken
    Option.iter (TraceSecrets.register "<NUGET_TOKEN>") nugetToken
    //-----------------------------------------------------------------------------
    // Target Declaration
    //-----------------------------------------------------------------------------

    Target.create "Clean" clean
    Target.create "DotnetRestore" dotnetRestore
    Target.create "UpdateChangelog" updateChangelog
    Target.createBuildFailure "RevertChangelog" revertChangelog // Do NOT put this in the dependency chain
    Target.createFinal "DeleteChangelogBackupFile" deleteChangelogBackupFile // Do NOT put this in the dependency chain
    Target.create "DotnetBuild" dotnetBuild
    Target.create "FSharpAnalyzers" fsharpAnalyzers
    Target.create "DotnetTest" dotnetTest
    Target.create "BinaryCompat" binaryCompat
    Target.create "WatchTests" watchTests
    Target.create "GenerateAssemblyInfo" generateAssemblyInfo
    Target.create "DotnetPack" dotnetPack
    Target.create "TestAnalyzerPackage" testAnalyzerPackage
    Target.create "PublishToNuGet" publishToNuget
    Target.create "GitRelease" gitRelease
    Target.create "GitHubRelease" githubRelease
    Target.create "FormatCode" formatCode
    Target.create "CheckFormatCode" checkFormatCode
    Target.create "Release" ignore // For local
    Target.create "Publish" ignore //For CI
    Target.create "CleanDocsCache" cleanDocsCache
    Target.create "BuildDocs" buildDocs
    Target.create "WatchDocs" watchDocs

    //-----------------------------------------------------------------------------
    // Target Dependencies
    //-----------------------------------------------------------------------------


    // Only call Clean if DotnetPack was in the call chain
    // Ensure Clean is called before DotnetRestore
    "Clean"
    ?=>! "DotnetRestore"

    "Clean"
    ==>! "DotnetPack"

    // Only call GenerateAssemblyInfo if Publish was in the call chain
    // Ensure GenerateAssemblyInfo is called after DotnetRestore and before DotnetBuild
    "DotnetRestore"
    ?=>! "GenerateAssemblyInfo"

    "GenerateAssemblyInfo"
    ?=>! "DotnetBuild"

    "GenerateAssemblyInfo"
    ==>! "PublishToNuGet"

    "GenerateAssemblyInfo"
    ?=>! "GitRelease"

    "GenerateAssemblyInfo"
    ==>! "Release"

    // Only call UpdateChangelog if Publish was in the call chain
    // Ensure UpdateChangelog is called after DotnetRestore and before GenerateAssemblyInfo
    "DotnetRestore"
    ?=>! "UpdateChangelog"

    "UpdateChangelog"
    ?=>! "GenerateAssemblyInfo"

    "CleanDocsCache"
    ==>! "BuildDocs"

    "DotnetBuild"
    ?=>! "BuildDocs"

    "DotnetBuild"
    ==>! "BuildDocs"


    "DotnetBuild"
    ==>! "WatchDocs"

    "UpdateChangelog"
    ==> "GitRelease"
    ==>! "Release"


    "DotnetRestore"
    ==> "CheckFormatCode"
    ==> "DotnetBuild"
    ==> "DotnetTest"
    ==> "BinaryCompat"
    ==> "DotnetPack"
    ==> "TestAnalyzerPackage"
    ==> "PublishToNuGet"
    ==> "GitHubRelease"
    ==>! "Publish"

    "DotnetRestore"
    ==>! "WatchTests"

//-----------------------------------------------------------------------------
// Target Start
//-----------------------------------------------------------------------------
[<EntryPoint>]
let main argv =
    argv
    |> Array.toList
    |> Context.FakeExecutionContext.Create false "build.fsx"
    |> Context.RuntimeContext.Fake
    |> Context.setExecutionContext

    initTargets ()
    Target.runOrDefaultWithArguments "TestAnalyzerPackage"

    0 // return an integer exit code
