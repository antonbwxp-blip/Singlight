param([Parameter(Mandatory=$true)][string]$AppPath)
$ErrorActionPreference='Stop'
function Get-VerifiedModel($Url,$Destination,$Digest) {
    & curl.exe --fail --location --silent --show-error --retry 4 --retry-all-errors --output $Destination $Url
    if ($LASTEXITCODE -or (Get-FileHash $Destination -Algorithm SHA256).Hash -ne $Digest) { throw "Download verification failed for $Destination" }
}
Get-VerifiedModel 'https://huggingface.co/Xenova/wav2vec2-base-960h/resolve/a19f851b3d42865797e410752b4c570c871e4825/onnx/model_quantized.onnx' "$AppPath\engine\words.onnx" 'CD5040C147381580ED73258143DD8E0C28E800A09E74EE42EE2B3E8CB4D760A3'
if (Test-Path -LiteralPath "$AppPath\engine\words-he.onnx") { throw 'Hebrew timing must be downloaded on demand.' }
Get-VerifiedModel 'https://github.com/microsoft/onnxruntime/releases/download/v1.32.0/onnxruntime-win-x64-1.32.0.zip' 'runtime.zip' 'AAA1D04FCF86BD31E84B90BC0CBDE80E632BD0720DCC5D8BA05C4FE45C09D127'
Expand-Archive -LiteralPath runtime.zip -DestinationPath word-runtime
$runtime="word-runtime\onnxruntime-win-x64-1.32.0"
Copy-Item "$runtime\lib\onnxruntime.dll" "$AppPath\engine" -Force
Copy-Item "$runtime\LICENSE" "$AppPath\licenses\ONNXRuntime-LICENSE.txt" -Force
Copy-Item "$runtime\ThirdPartyNotices.txt" "$AppPath\licenses\ONNXRuntime-ThirdPartyNotices.txt" -Force
