.DEFAULT_GOAL := commands

.PHONY: commands help build build-force open test release deploy show release-init release-test
commands:
	@node -e "console.log(['Comandos disponibles','---------------------------------------------------------------','  make build','  make open','  make test','  make release','  make deploy','  make show','  make release-init','  make release-test','  make help','---------------------------------------------------------------'].join('\n'))"

help:
	@node -e "console.log(['Comandos disponibles','---------------------------------------------------------------','  make build          Compila la aplicacion','  make open           Abre la carpeta de compilacion','  make test           Ejecuta las pruebas','  make release        Prepara la version local','  make deploy         Publica la version','  make show           Muestra la informacion de publicacion','  make release-init   Configura la publicacion','  make release-test   Prueba los scripts de publicacion','  make help           Muestra esta ayuda','---------------------------------------------------------------','','Para elegir el proyecto:','  make release-init PROJECT=ruta/al/proyecto.csproj'].map(line=>line.replace(/^(  make [a-z-]+)/, (_, command) => '\x1b[36m' + command + '\x1b[0m')).join('\n'))"

build:
	dotnet publish IMGViewer/IMGViewer.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true

build-force:
	powershell.exe -NoProfile -Command "$$process = Get-Process -Name IMGViewer -ErrorAction SilentlyContinue; if ($$process) { $$process | Stop-Process -Force }; exit 0"
	$(MAKE) build

open:
	powershell.exe -NoProfile -Command "Invoke-Item -LiteralPath 'IMGViewer/bin/Release/net10.0-windows/win-x64/publish'"

test:
	dotnet run --project tests/IMGViewer.Composition.Tests/IMGViewer.Composition.Tests.csproj

release:
	node release/scripts/build.mjs

deploy:
	node release/scripts/deploy.mjs

show:
	node release/scripts/show.mjs

release-init:
	node release/scripts/init.mjs $(if $(PROJECT),--project "$(PROJECT)")

release-test:
	node --test release/scripts/*.test.mjs
