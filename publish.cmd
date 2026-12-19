@echo off
rem Builds dist\PeteKonnect.exe: one self-contained file, no .NET install needed to run it.
cd /d "%~dp0"
rem A running PeteKonnect.exe can't be overwritten but can be renamed: move it aside first.
if exist dist\PeteKonnect.old.exe del /q dist\PeteKonnect.old.exe 2>nul
if exist dist\PeteKonnect.exe if not exist dist\PeteKonnect.old.exe ren dist\PeteKonnect.exe PeteKonnect.old.exe
dotnet publish src\PeteKonnect\PeteKonnect.csproj -c Release -r win-x64 --self-contained true ^
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true ^
  -p:EnableCompressionInSingleFile=true -p:DebugType=none -o dist
