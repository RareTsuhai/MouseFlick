@echo off
dotnet publish MouseFlick\MouseFlick.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o publish
pause
