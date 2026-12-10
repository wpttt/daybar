[CmdletBinding()]
param(
    [Parameter(Mandatory = $false)]
    [string]$Solution = "DayBar.sln"
)

$ErrorActionPreference = "Stop"
$lines = & dotnet list $Solution package --vulnerable --include-transitive --format json
if ($LASTEXITCODE -ne 0) {
    throw "dotnet list package failed with exit code $LASTEXITCODE"
}

$report = ($lines -join [Environment]::NewLine) | ConvertFrom-Json
$findings = @(
    foreach ($project in @($report.projects)) {
        foreach ($framework in @($project.frameworks)) {
            foreach ($package in @($framework.topLevelPackages) + @($framework.transitivePackages)) {
                if ($null -ne $package -and @($package.vulnerabilities).Count -gt 0) {
                    [pscustomobject]@{
                        Project = $project.path
                        Framework = $framework.framework
                        Package = $package.id
                        Version = $package.resolvedVersion
                        Advisories = (@($package.vulnerabilities) | ForEach-Object { $_.advisoryurl }) -join ", "
                    }
                }
            }
        }
    }
)

if ($findings.Count -gt 0) {
    $findings | Format-Table -AutoSize | Out-String | Write-Error
    throw "Found $($findings.Count) vulnerable package reference(s)."
}

Write-Output "No known vulnerable direct or transitive NuGet packages."
