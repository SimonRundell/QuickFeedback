@echo off
rem Builds a single self-contained QuickFeedback.exe for win-x64. No trimming: WinForms is not trim-safe.
dotnet publish src\QuickFeedback\QuickFeedback.csproj -c Release -r win-x64 --self-contained true ^
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true ^
  -p:EnableCompressionInSingleFile=true -p:DebugType=none -o publish
