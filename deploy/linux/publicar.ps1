[CmdletBinding(DefaultParameterSetName='Local')]
param(
    [Parameter(Mandatory,ParameterSetName='Remoto')]
    [ValidatePattern('^[a-zA-Z0-9_][a-zA-Z0-9_.-]*(@[a-zA-Z0-9][a-zA-Z0-9.-]*)?$')]
    [string] $Servidor,
    [Parameter(ParameterSetName='Local')]
    [switch] $SoloEmpaquetar
)
$ErrorActionPreference = 'Stop'
function Invoke-Checked([string] $Tool, [string[]] $Arguments) {
    & $Tool @Arguments
    if ($LASTEXITCODE -ne 0) { throw "Error de $Tool ($LASTEXITCODE)" }
}
if (!$Servidor -and !$SoloEmpaquetar) { throw 'Indique -SoloEmpaquetar o -Servidor usuario@host.' }
$raiz = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$uid = [guid]::NewGuid().ToString('N')
$temp = Join-Path $env:TEMP "jurigest-build-$uid"
Push-Location $raiz
try {
    $commit = Invoke-Checked git @('rev-parse','--short','HEAD')
    $dirty = Invoke-Checked git @('status','--porcelain','--','src')
    if ($dirty) {
        Write-Warning 'Se incluyen los cambios locales de archivos versionados de src. Los archivos sin seguimiento quedan fuera.'
        $commit = "$commit-local"
    }
    $version = "jurigest-$(Get-Date -Format 'yyyyMMdd-HHmmss')-$commit-$($uid.Substring(0,8))"
    $paquete = Join-Path $env:TEMP "$version.tar.gz"
    $out = Join-Path $temp 'out'
    $null = New-Item -ItemType Directory -Path $temp
    # Solo fuentes versionadas. No copiar bin, obj, documentos locales ni secretos de usuario.
    $files = Invoke-Checked git @('-c','core.quotepath=false','ls-files','--','src','.editorconfig','global.json','Directory.Build.*','Directory.Packages.props')
    foreach ($path in $files) {
        $target = Join-Path $temp $path
        $null = [IO.Directory]::CreateDirectory((Split-Path $target))
        Copy-Item -LiteralPath $path -Destination $target
    }
    Set-Location $temp
    foreach ($name in 'API','Web') {
        $dest = Join-Path $out $name.ToLowerInvariant()
        Invoke-Checked dotnet @('publish',"src/Jurigest.$name/Jurigest.$name.csproj",'-c','Release','-r','linux-x64','--self-contained','true','-o',$dest)
        $dev = Join-Path $dest 'appsettings.Development.json'
        if (Test-Path -LiteralPath $dev) { Remove-Item -LiteralPath $dev }
    }
    Invoke-Checked dotnet @('ef','migrations','bundle','--project','src/Jurigest.Persistence','--startup-project','src/Jurigest.API','--configuration','Release','--target-runtime','linux-x64','--self-contained','--output',(Join-Path $out 'efbundle'))
    foreach ($path in 'api/Jurigest.API','web/Jurigest.Web','efbundle') {
        if (!(Test-Path -LiteralPath (Join-Path $out $path) -PathType Leaf)) { throw "Falta $path" }
    }
    Invoke-Checked tar @('-czf',$paquete,'-C',$out,'.')
    Write-Host "Paquete: $paquete"
    if ($Servidor) {
        Invoke-Checked scp @($paquete,"${Servidor}:/tmp/")
        Invoke-Checked ssh @('-t',$Servidor,"sudo jurigest-activar /tmp/$version.tar.gz")
        Remove-Item -LiteralPath $paquete
    }
} finally {
    Pop-Location
    if ((Test-Path -LiteralPath $temp) -and ((Resolve-Path -LiteralPath $temp).Path -eq (Join-Path $env:TEMP "jurigest-build-$uid"))) {
        Remove-Item -LiteralPath $temp -Recurse -Force
    }
}
