# Builds TabPanel.apk without Gradle (aapt2 + javac + d8 + apksigner).
# Local builds use a debug key. CI can provide a persistent release key through
# ANDROID_KEYSTORE_PATH, ANDROID_KEYSTORE_PASSWORD, ANDROID_KEY_ALIAS and
# ANDROID_KEY_PASSWORD environment variables.
# Needs: ..\..\tabpanel-tools\jdk and ..\..\tabpanel-tools\sdk
# (platforms;android-19 and build-tools).

$ErrorActionPreference = 'Stop'
$here  = Split-Path -Parent $MyInvocation.MyCommand.Path
$tools = Join-Path (Split-Path -Parent (Split-Path -Parent $here)) 'tabpanel-tools'
$jdk   = if ($env:JAVA_HOME) { $env:JAVA_HOME } else { (Get-ChildItem (Join-Path $tools 'jdk') -Directory | Select-Object -First 1).FullName }
$sdk   = if ($env:ANDROID_SDK_ROOT) { $env:ANDROID_SDK_ROOT } elseif ($env:ANDROID_HOME) { $env:ANDROID_HOME } else { Join-Path $tools 'sdk' }
$bt    = (Get-ChildItem (Join-Path $sdk 'build-tools') -Directory | Sort-Object Name | Select-Object -Last 1).FullName
$jar   = Join-Path $sdk 'platforms\android-19\android.jar'
$env:JAVA_HOME = $jdk
$out   = Join-Path $here 'build'
if (Test-Path $out) { Remove-Item $out -Recurse -Force }
New-Item -ItemType Directory $out, "$out\classes" | Out-Null

& "$bt\aapt2.exe" compile --dir "$here\res" -o "$out\res.zip"
if ($LASTEXITCODE) { throw 'aapt2 compile failed' }
& "$bt\aapt2.exe" link -o "$out\app.apk" -I $jar --manifest "$here\AndroidManifest.xml" --min-sdk-version 19 --target-sdk-version 19 "$out\res.zip"
if ($LASTEXITCODE) { throw 'aapt2 link failed' }

$src = Get-ChildItem "$here\src" -Recurse -Filter *.java | ForEach-Object FullName
& "$jdk\bin\javac.exe" -source 8 -target 8 -Xlint:-options -bootclasspath $jar -d "$out\classes" $src
if ($LASTEXITCODE) { throw 'javac failed' }

$cls = Get-ChildItem "$out\classes" -Recurse -Filter *.class | ForEach-Object FullName
& "$bt\d8.bat" --lib $jar --min-api 19 --output $out $cls
if ($LASTEXITCODE) { throw 'd8 failed' }

Push-Location $out
& "$jdk\bin\jar.exe" uf app.apk classes.dex
Pop-Location

$keystorePath = $env:ANDROID_KEYSTORE_PATH
if ($keystorePath) {
  $required = @('ANDROID_KEYSTORE_PASSWORD', 'ANDROID_KEY_ALIAS', 'ANDROID_KEY_PASSWORD')
  foreach ($name in $required) {
    if (-not [Environment]::GetEnvironmentVariable($name)) {
      throw "Missing required environment variable: $name"
    }
  }
  if (-not (Test-Path $keystorePath)) { throw "Keystore not found: $keystorePath" }
  $ksArgs = @(
    '--ks', $keystorePath,
    '--ks-pass', "pass:$env:ANDROID_KEYSTORE_PASSWORD",
    '--ks-key-alias', $env:ANDROID_KEY_ALIAS,
    '--key-pass', "pass:$env:ANDROID_KEY_PASSWORD"
  )
} else {
  # Convenient for local testing only. Do not distribute debug-signed APKs.
  $keystorePath = Join-Path $here 'debug.keystore'
  if (-not (Test-Path $keystorePath)) {
    & "$jdk\bin\keytool.exe" -genkeypair -keystore $keystorePath -storepass android -keypass android -alias key -keyalg RSA -keysize 2048 -validity 10000 -dname 'CN=TabPanel'
    if ($LASTEXITCODE) { throw 'debug keystore generation failed' }
  }
  $ksArgs = @('--ks', $keystorePath, '--ks-pass', 'pass:android', '--ks-key-alias', 'key', '--key-pass', 'pass:android')
}

& "$bt\zipalign.exe" -f 4 "$out\app.apk" "$out\aligned.apk"
if ($LASTEXITCODE) { throw 'zipalign failed' }
& "$bt\apksigner.bat" sign @ksArgs --out "$here\TabPanel.apk" "$out\aligned.apk"
if ($LASTEXITCODE) { throw 'apksigner failed' }
Write-Host "OK -> $here\TabPanel.apk"
