@echo off
rem Builds the signed Android release: dist\OpenFF3-Enhanced-<version>-android.apk and its .sha256 beside it, which is
rem what a GitHub release carries and the game updates itself from. Needs the Android workload, the Android SDK at
rem C:\Android\sdk and the signing key C:\FF3\keys\openff3.keystore. The key's password is asked for unless the
rem environment variable OPENFF_KEYPASS already holds it (it is never stored anywhere).
rem
rem The version is the ApplicationDisplayVersion in OpenFF.Android\OpenFF.Android.csproj (keep it the same as the
rem Windows version) and this line; ApplicationVersion in the csproj must go up by one with every release.
setlocal
set VERSION=1.1.0
set KEYSTORE=C:\FF3\keys\openff3.keystore
set SDK=C:\Android\sdk
cd /d "%~dp0"
if not exist "%KEYSTORE%" ( echo The signing key is not at %KEYSTORE% & goto fail )
if not defined OPENFF_KEYPASS (
  for /f "usebackq delims=" %%P in (`powershell -NoProfile -Command "$s = Read-Host 'Keystore password' -AsSecureString; [Runtime.InteropServices.Marshal]::PtrToStringAuto([Runtime.InteropServices.Marshal]::SecureStringToBSTR($s))"`) do set OPENFF_KEYPASS=%%P
)
if not defined OPENFF_KEYPASS goto fail
dotnet build OpenFF.Android\OpenFF.Android.csproj -c Release -p:OpenFFKeystore=%KEYSTORE% -p:AndroidSdkDirectory=%SDK% -nologo -v q || goto fail
set BUILT=OpenFF.Android\bin\Release\net8.0-android\com.openff.ff3enhanced-Signed.apk
if not exist "%BUILT%" goto fail
if not exist dist mkdir dist
set OUT=dist\OpenFF3-Enhanced-%VERSION%-android.apk
copy /y "%BUILT%" "%OUT%" >nul || goto fail
powershell -NoProfile -Command "$f = [IO.File]::OpenRead((Resolve-Path '%OUT%')); $h = -join ([Security.Cryptography.SHA256]::Create().ComputeHash($f) | ForEach-Object { $_.ToString('x2') }); $f.Close(); Set-Content -NoNewline -Encoding ascii '%OUT%.sha256' ($h + '  OpenFF3-Enhanced-%VERSION%-android.apk')" || goto fail
echo.
echo %OUT%: the release, and its .sha256 beside it.
exit /b 0

:fail
echo publish-android failed
exit /b 1
