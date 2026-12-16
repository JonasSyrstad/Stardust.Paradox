param(
	[Parameter(Mandatory = $true)]
	[string] $PackageDirectory,
	[ValidateSet('All', 'Stardust.Paradox.Data.Annotations', 'Stardust.Paradox.Data',
		'Stardust.Paradox.Data.Providers.Gremlin', 'Stardust.Paradox.Data.InMemory', 'Stardust.Paradox.Data.Linq')]
	[string] $PackageSelection = 'All',
	[bool] $AllowExisting = $false
)

$ErrorActionPreference = 'Stop'
if ([string]::IsNullOrWhiteSpace($env:NUGET_API_KEY)) {
	throw 'NuGet trusted publishing did not provide a temporary API key.'
}

$manifest = Get-Content -LiteralPath (Join-Path $PackageDirectory 'manifest.json') -Raw | ConvertFrom-Json
$projects = @(
	'Stardust.Paradox.Data.Annotations',
	'Stardust.Paradox.Data',
	'Stardust.Paradox.Data.Providers.Gremlin',
	'Stardust.Paradox.Data.InMemory',
	'Stardust.Paradox.Data.Linq'
)
if ($PackageSelection -ne 'All') { $projects = @($projects | Where-Object { $_ -eq $PackageSelection }) }
if (@($manifest).Count -ne $projects.Count) { throw "Package manifest must contain exactly $($projects.Count) selected package(s)." }

$toPublish = @()
$existing = @()
foreach ($project in $projects) {
	$matches = @($manifest | Where-Object { $_.id -ceq $project })
	if ($matches.Count -ne 1) { throw "Package manifest must contain exactly one $project." }
	$package = $matches[0]
	if ([string]::IsNullOrWhiteSpace($package.version) -or
		[string]::IsNullOrWhiteSpace($package.file) -or
		[System.IO.Path]::GetFileName($package.file) -cne $package.file -or
		-not (Test-Path -LiteralPath (Join-Path $PackageDirectory $package.file) -PathType Leaf)) {
		throw "Invalid package entry for $project."
	}

	$url = 'https://api.nuget.org/v3-flatcontainer/' + $project.ToLowerInvariant() + '/index.json'
	try {
		$versions = (Invoke-RestMethod -Uri $url -ErrorAction Stop).versions
		if ($null -eq $versions) { throw "Invalid NuGet.org version response for $project." }
	} catch {
		if ($_.Exception.Response -and [int]$_.Exception.Response.StatusCode -eq 404) {
			$versions = @()
		} else {
			throw
		}
	}
	if ($versions -contains $package.version) {
		$existing += $package
	} else {
		$toPublish += $package
	}
}

if ($existing.Count -gt 0) {
	$existing | ForEach-Object { Write-Warning "Already published: $($_.id) $($_.version)" }
	if (-not $AllowExisting) {
		throw 'Existing versions detected. Bump their project versions, or explicitly allow existing versions to resume a partial publication.'
	}
	Write-Warning 'Existing versions will be skipped without checking whether their contents match these packages.'
}

foreach ($package in $toPublish) {
	Write-Host "Publishing $($package.id) $($package.version)"
	dotnet nuget push (Join-Path $PackageDirectory $package.file) --source 'https://api.nuget.org/v3/index.json' --api-key $env:NUGET_API_KEY
	if ($LASTEXITCODE -ne 0) { throw "Publishing $($package.id) failed with exit code $LASTEXITCODE. Earlier packages may already have been published." }
}
Write-Host "Published $($toPublish.Count) package(s); skipped $($existing.Count) existing version(s)."
