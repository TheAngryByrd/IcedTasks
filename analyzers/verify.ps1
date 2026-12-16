$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    dotnet tool restore --tool-manifest .config/dotnet-tools.json
    if ($LASTEXITCODE) { throw 'Analyzer restore failed.' }
    dotnet build IcedTasks.Analyzers -c Release
    if ($LASTEXITCODE) { throw 'Analyzer build failed.' }

    foreach ($runtime in 'false','true') {
        dotnet build tests/Cases.fsproj -c Release -p:RuntimeAsync=$runtime
        if ($LASTEXITCODE) { throw "Consumer build failed for RuntimeAsync=$runtime." }

        $report = Join-Path 'tests/obj' "cases-$runtime-$([guid]::NewGuid()).sarif"
        dotnet tool run fsharp-analyzers -- --project tests/Cases.fsproj --property RuntimeAsync=$runtime --property Configuration=Release --analyzers-path IcedTasks.Analyzers/bin/Release/net10.0 --fail-on-type-errors --report $report
        if ($LASTEXITCODE) { throw "Analyzer run failed for RuntimeAsync=$runtime." }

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
            initLoop = 'let! result = initLoop'
        }
        if ($runtime -eq 'true') {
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
