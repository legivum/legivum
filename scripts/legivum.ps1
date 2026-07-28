$ErrorActionPreference = "Stop"

& node (Join-Path $PSScriptRoot "legivum.mjs") @args
exit $LASTEXITCODE
