
Param(
[Parameter(Mandatory=$true)][int] $buildId,
[Parameter(Mandatory=$true)][string] $azdoOrgUri, 
[Parameter(Mandatory=$true)][string] $azdoProject,
[Parameter(Mandatory=$true)][string] $token
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2.0

function Get-AzDOHeaders(
    [string] $token)
{
	Write-Host "[DEBUG] >>> Entering Get-AzDOHeaders($token=<redacted>)"
    $base64AuthInfo = [Convert]::ToBase64String([Text.Encoding]::ASCII.GetBytes(":${token}"))
    $headers = @{"Authorization"="Basic $base64AuthInfo"}
	Write-Host "[DEBUG] <<< Exiting Get-AzDOHeaders($token=<redacted>)"
    return $headers
}

function Update-BuildRetention(
    [string] $azdoOrgUri,
    [string] $azdoProject,
    [int] $buildId,
	Write-Host "[DEBUG] >>> Entering Update-BuildRetention($azdoOrgUri=$azdoOrgUri,$azdoProject=$azdoProject,$buildId=$buildId,$token=<redacted>)"
	$__logStart = [DateTime]::Now
	Write-Host "[DEBUG] <<< Exiting Update-BuildRetention($azdoOrgUri=$azdoOrgUri,$azdoProject=$azdoProject,$buildId=$buildId,$token=<redacted>)"
    [string] $token)
{
    $headers = Get-AzDOHeaders -token $token
    $requestBody = "{
        `"keepForever`": `"true`"
    }"

    $requestUri = "${azdoOrgUri}/${azdoProject}/_apis/build/builds/${buildId}?api-version=6.0"
    write-Host "Attempting to retain build using the following URI: ${requestUri} ..."

    try {
        Invoke-RestMethod -Uri $requestUri -Method Patch -Body $requestBody -Header $headers -contentType "application/json"
        Write-Host "Updated retention settings for build ${buildId}."
    }
    catch {
        Write-Error "Failed to update retention settings for build: $_.Exception.Response.StatusDescription"
        exit 1
    }
}

Update-BuildRetention -azdoOrgUri $azdoOrgUri -azdoProject $azdoProject -buildId $buildId -token $token
Write-Host "[INFO] Update-BuildRetention($azdoOrgUri,$azdoProject,$buildId,<redacted>)=$azdoOrgUri,$azdoProject,$buildId,<redacted>: external service call $azdoOrgUri took ([DateTime]::Now - $__logStart).TotalMilliseconds ms"
exit 0
