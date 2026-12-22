$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    dotnet tool restore --tool-manifest .config/dotnet-tools.json
    if ($LASTEXITCODE) { throw 'Analyzer restore failed.' }
    dotnet build IcedTasks.Analyzers -c Release
    if ($LASTEXITCODE) { throw 'Analyzer build failed.' }

    dotnet build tests/Cases.fsproj -c Release
    if ($LASTEXITCODE) { throw 'Consumer build failed.' }

    $runs = 'net10.0','net11.0' | ForEach-Object -Parallel {
        Set-Location $using:PSScriptRoot
        $report = Join-Path 'tests/obj' "cases-$_-$([guid]::NewGuid()).sarif"
        $output = dotnet tool run fsharp-analyzers -- --project tests/Cases.fsproj --property TargetFramework=$_ --property Configuration=Release --analyzers-path IcedTasks.Analyzers/bin/Release/net10.0 --fail-on-type-errors --report $report 2>&1
        [pscustomobject]@{ Framework = $_; Report = $report; ExitCode = $LASTEXITCODE; Output = $output }
    }

    foreach ($run in $runs) {
        $run.Output | Out-Host
        if ($run.ExitCode) { throw "Analyzer run failed for $($run.Framework)." }
        $report = $run.Report
        $expected = @{
            remainingWork = 'let! rest = remainingWork'
            wrapped = 'return! CancellableTask.map id (wrapped'
            cleanup = 'return! cleanup'
            started = 'return! started'
            first = 'let! result = first'
            ordinary = 'return! ordinary'
            count = 'let! x = count'
            nested = 'return! nested'
            resource = 'return! resource'
            handler = 'return! handler'
            mixedPaths = 'let! x = mixedPaths'
            outside = 'let! value = outside'
            guardedBad = 'let! result = guardedBad'
            guardedTryBad = 'let! result = guardedTryBad'
            guardedFinallyBad = 'let! result = guardedFinallyBad'
            initLoop = 'let! result = initLoop'
            derivedState = 'return! derivedState'
            customRun = 'return! customRun'
        }
        if ($run.Framework -eq 'net11.0') {
            $expected.runtime = 'return! runtime'
            $expected.state = 'return! state'
            $expected.derived = 'return! derived'
        }
        $source = Get-Content tests/Examples.fs
        $results = (Get-Content $report -Raw | ConvertFrom-Json).runs.results
        $actual = foreach ($result in $results) {
            $location = $result.locations[0].physicalLocation
            if ($result.ruleId -ne 'ICED001' -or $location.artifactLocation.uri -notlike '*Examples.fs' -or $result.message.text -notmatch "call to '([^']+)'") {
                throw "Unexpected diagnostic in $report"
            }
            $callee = $Matches[1]
            $line = $source[$location.region.startLine - 1]
            if (!$expected.ContainsKey($callee) -or !$line.Contains($expected[$callee])) {
                throw "Expected a call to $callee at $line"
            }
            $callee
        }
        if ((($actual | Sort-Object) -join ',') -cne (($expected.Keys | Sort-Object) -join ',')) {
            throw "Expected $($expected.Keys). Got $actual. See $report."
        }
    }
}
finally {
    Pop-Location
}
