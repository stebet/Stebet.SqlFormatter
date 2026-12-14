param(
    [Parameter(Mandatory)][string]$Feed,
    [Parameter(Mandatory)][version]$Version
)
$ErrorActionPreference = 'Stop'

function Read-PackageXml($Zip, $Name) {
    $reader = [IO.StreamReader]::new($Zip.GetEntry($Name).Open())
    try { [xml]$reader.ReadToEnd() } finally { $reader.Dispose() }
}

# NuGet normalizes leading zeroes, as does the [version] parameter above.
$tool = 'Stebet.SqlFormatter'
$pointer = Get-Item -LiteralPath (Join-Path $Feed "$tool.$Version.nupkg")
$zip = [IO.Compression.ZipFile]::OpenRead($pointer.FullName)
try {
    $settings = Read-PackageXml $zip 'tools/any/any/DotnetToolSettings.xml'
} finally { $zip.Dispose() }

$implementations = $settings.DotNetCliTool.RuntimeIdentifierPackages.RuntimeIdentifierPackage.Id
if (!$implementations) { throw 'The tool selector advertises no implementations.' }
$ids = @($tool, "$tool.Analyzers") + $implementations
if (@(Get-ChildItem -LiteralPath $Feed -Filter '*.nupkg').Count -ne $ids.Count) {
    throw 'Unexpected number of packages in the feed.'
}

foreach ($id in $ids) {
    $package = Get-Item -LiteralPath (Join-Path $Feed "$id.$Version.nupkg")
    $zip = [IO.Compression.ZipFile]::OpenRead($package.FullName)
    try {
        $metadata = (Read-PackageXml $zip "$id.nuspec").package.metadata
        if ($metadata.id -ne $id -or $metadata.version -ne $Version.ToString()) {
            throw "Incorrect package identity in $($package.Name)"
        }
        if ($metadata.license.InnerText -ne 'MIT' -or !$zip.GetEntry('LICENSE') -or
            !$zip.GetEntry($metadata.readme) -or !$zip.GetEntry($metadata.icon)) {
            throw "Missing license, README or icon in $($package.Name)"
        }
    } finally { $zip.Dispose() }
}
