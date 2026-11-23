Offline Prerequisite Installers Folder
======================================

Place the following official Microsoft offline installers in this folder
before distributing SetupWizard.exe:

1. IIS URL Rewrite Module 2.1 (x64):
   Filename: rewrite_amd64_en-US.msi
   Source:   https://www.iis.net/downloads/microsoft/url-rewrite

2. .NET 8.0 Hosting Bundle (includes .NET 8 Runtime + ASP.NET Core Module V2 for IIS):
   Filename: dotnet-hosting-8.0-win.exe
   Source:   https://dotnet.microsoft.com/en-us/download/dotnet/8.0

3. .NET Framework 4.8 Offline Installer (optional fallback if target Windows does not have 4.8):
   Filename: ndp48-x86-x64-allos-enu.exe
   Source:   https://dotnet.microsoft.com/en-us/download/dotnet-framework/net48

Note: You can customize any of these filenames in installer.config.json without recompiling.
