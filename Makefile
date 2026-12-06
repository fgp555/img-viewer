.DEFAULT_GOAL := build

.PHONY: build open
build:
	dotnet publish IMGViewer/IMGViewer.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true

open:
	powershell.exe -NoProfile -Command "Invoke-Item -LiteralPath 'IMGViewer/bin/Release/net10.0-windows/win-x64/publish'"
