.DEFAULT_GOAL := build

.PHONY: build open test
build:
	dotnet publish IMGViewer/IMGViewer.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true

open:
	powershell.exe -NoProfile -Command "Invoke-Item -LiteralPath 'IMGViewer/bin/Release/net10.0-windows/win-x64/publish'"

test:
	dotnet run --project tests/IMGViewer.Composition.Tests/IMGViewer.Composition.Tests.csproj
