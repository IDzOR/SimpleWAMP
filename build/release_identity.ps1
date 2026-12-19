function Get-ReleasePackageFiles {
    param(
        [Parameter(Mandatory)] [string] $Version,
        [string] $Tag,
        [string] $ZipName
    )

    if ($Version -cnotmatch '\A(?:0|[1-9][0-9]{0,4})(?:\.(?:0|[1-9][0-9]{0,4})){2}\z' -or
        @($Version.Split('.') | Where-Object { [int] $_ -gt 65534 }).Count -ne 0) {
        throw 'A final VERSION (X.Y.Z, components 0..65534) is required for a release.'
    }
    $expectedTag = "v$Version"
    if ($PSBoundParameters.ContainsKey('Tag') -and $Tag -cne $expectedTag) {
        throw "Release tag '$Tag' does not match VERSION; expected $expectedTag."
    }
    $expectedZip = "SimpleWAMP-$Version.zip"
    if ($PSBoundParameters.ContainsKey('ZipName') -and $ZipName -cne $expectedZip) {
        throw "Release archive '$ZipName' does not match VERSION; expected $expectedZip."
    }
    return @{ Zip = $expectedZip; Checksum = "$expectedZip.sha256" }
}
