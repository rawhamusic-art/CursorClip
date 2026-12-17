param(
    [Parameter(ValueFromRemainingArguments = $true)]
    [string[]]$DotnetArgs
)

$userDotnet = Join-Path $env:USERPROFILE ".dotnet\dotnet.exe"
if (Test-Path $userDotnet) {
    $env:DOTNET_ROOT = Join-Path $env:USERPROFILE ".dotnet"
    & $userDotnet @DotnetArgs
    exit $LASTEXITCODE
}

& dotnet @DotnetArgs
exit $LASTEXITCODE
