param(
	[Parameter(Mandatory = $true)]
	[string] $OutputDirectory,
	[ValidateSet('All', 'Stardust.Paradox.Data.Annotations', 'Stardust.Paradox.Data',
		'Stardust.Paradox.Data.Providers.Gremlin', 'Stardust.Paradox.Data.InMemory', 'Stardust.Paradox.Data.Linq')]
	[string] $PackageSelection = 'All'
)

$ErrorActionPreference = 'Stop'
$projects = @(
	'Stardust.Paradox.Data.Annotations',
	'Stardust.Paradox.Data',
	'Stardust.Paradox.Data.Providers.Gremlin',
	'Stardust.Paradox.Data.InMemory',
	'Stardust.Paradox.Data.Linq'
)
if ($PackageSelection -ne 'All') { $projects = @($projects | Where-Object { $_ -eq $PackageSelection }) }

if (Test-Path -LiteralPath $OutputDirectory) {
	if (@(Get-ChildItem -LiteralPath $OutputDirectory -Force).Count -ne 0) {
		throw "Package output directory must be empty: $OutputDirectory"
	}
} else {
	New-Item -ItemType Directory -Path $OutputDirectory | Out-Null
}

foreach ($project in $projects) {
	$projectPath = Join-Path (Join-Path 'src' $project) "$project.csproj"
	dotnet pack $projectPath --configuration Release --output $OutputDirectory -p:GeneratePackageOnBuild=false
	if ($LASTEXITCODE -ne 0) { throw "Packing $project failed with exit code $LASTEXITCODE." }
}

Add-Type -AssemblyName System.IO.Compression.FileSystem
$packages = @(Get-ChildItem -LiteralPath $OutputDirectory -Filter '*.nupkg' -File)
if ($packages.Count -ne $projects.Count) {
	throw "Expected $($projects.Count) NuGet packages, found $($packages.Count)."
}

$manifest = @()
foreach ($package in $packages) {
	$archive = [System.IO.Compression.ZipFile]::OpenRead($package.FullName)
	try {
		$entries = @($archive.Entries | Where-Object { $_.FullName -match '^[^/]+\.nuspec$' })
		if ($entries.Count -ne 1) { throw "Expected one nuspec in $($package.Name)." }
		$reader = [System.IO.StreamReader]::new($entries[0].Open())
		try { [xml] $nuspec = $reader.ReadToEnd() } finally { $reader.Dispose() }
		$id = [string] $nuspec.package.metadata.id
		$version = [string] $nuspec.package.metadata.version
		if ($projects -cnotcontains $id -or [string]::IsNullOrWhiteSpace($version)) {
			throw "Unexpected package identity '$id' version '$version' in $($package.Name)."
		}
		if ($manifest.id -contains $id) { throw "Duplicate package ID: $id" }
		$manifest += [pscustomobject]@{ id = $id; version = $version; file = $package.Name }
	} finally { $archive.Dispose() }
}

foreach ($project in $projects) {
	if ($manifest.id -cnotcontains $project) { throw "Missing package: $project" }
}
ConvertTo-Json -InputObject @($manifest) | Set-Content -LiteralPath (Join-Path $OutputDirectory 'manifest.json') -Encoding UTF8
$manifest | Format-Table -AutoSize
