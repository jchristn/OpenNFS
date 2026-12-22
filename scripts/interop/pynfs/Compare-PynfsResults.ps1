[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$ResultsJsonPath,
    [string]$ExpectedFailuresPath = (Join-Path $PSScriptRoot "nfs41-expected-failures.txt")
)

# Compares a pynfs --jsonout results document with an expected-failures list (one code per line,
# '#' starts a reason comment). Exits 1 when any failure is not listed, 0 otherwise. Listed codes that
# passed are reported so the list can be trimmed.

$ErrorActionPreference = "Stop"

if (-not (Test-Path $ResultsJsonPath -PathType Leaf)) {
    throw "The pynfs results file '$ResultsJsonPath' does not exist."
}

$expected = @{}
if (Test-Path $ExpectedFailuresPath -PathType Leaf) {
    foreach ($rawLine in Get-Content -Path $ExpectedFailuresPath) {
        $line = $rawLine
        $reason = ""
        $hashIndex = $line.IndexOf("#")
        if ($hashIndex -ge 0) {
            $reason = $line.Substring($hashIndex + 1).Trim()
            $line = $line.Substring(0, $hashIndex)
        }

        $line = $line.Trim()
        if ($line.Length -gt 0) {
            $expected[$line] = $reason
        }
    }
}

$results = Get-Content -Raw -Path $ResultsJsonPath | ConvertFrom-Json
$passed = 0
$notRun = 0
$unexpected = New-Object System.Collections.Generic.List[string]
$expectedSeen = New-Object System.Collections.Generic.List[string]
$unexpectedPasses = New-Object System.Collections.Generic.List[string]

foreach ($case in $results.testcase) {
    $code = [string]$case.code
    if ($null -ne $case.PSObject.Properties["failure"]) {
        if ($expected.ContainsKey($code)) {
            $expectedSeen.Add($code)
        }
        else {
            $unexpected.Add("$code ($($case.name)): $($case.failure.message)")
        }
    }
    elseif ($null -ne $case.PSObject.Properties["skipped"]) {
        $notRun++
    }
    else {
        $passed++
        if ($expected.ContainsKey($code)) {
            $unexpectedPasses.Add($code)
        }
    }
}

$failed = $unexpected.Count + $expectedSeen.Count
Write-Host "pynfs: $($results.tests) tests, $passed passed, $failed failed ($($expectedSeen.Count) expected), $notRun not run"
foreach ($entry in $expectedSeen) { Write-Host "expected failure: $entry # $($expected[$entry])" }
foreach ($entry in $unexpectedPasses) { Write-Host "listed as expected but passed: $entry" }
foreach ($entry in $unexpected) { Write-Host "UNEXPECTED FAILURE: $entry" }

if ($unexpected.Count -gt 0) {
    exit 1
}

exit 0
