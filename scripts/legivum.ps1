$ErrorActionPreference = "Stop"

if (-not (Get-Command node -ErrorAction SilentlyContinue)) {
    [Console]::Error.WriteLine("Required executable is unavailable: node")
    exit 3
}

& node (Join-Path $PSScriptRoot "legivum.mjs") @args
exit $LASTEXITCODE
