#!/usr/bin/env bash
set -euo pipefail
directory="$(cd -- "$(dirname -- "$0")" && pwd)"
if [[ ! -f "$directory/Octopus.Board.dll" ]]; then
    echo "Ejecutá este archivo desde la carpeta publicada de Octopus Board." >&2
    exit 1
fi
if ! command -v dotnet >/dev/null; then
    echo "Instalá ASP.NET Core Runtime 10 para ejecutar Octopus Board." >&2
    exit 1
fi
export OCTOPUS_DATA="${OCTOPUS_DATA:-${XDG_DATA_HOME:-$HOME/.local/share}/octopus-board}"
listen="${OCTOPUS_URL:-http://127.0.0.1:5080}"
if [[ ! -f "$OCTOPUS_DATA/board.db" || "${1:-}" = "--bootstrap" ]]; then
    if [[ -z "${OCTOPUS_ADMIN_LOGIN:-}" ]]; then read -rp 'Usuario administrador inicial: ' OCTOPUS_ADMIN_LOGIN; fi
    if [[ -z "${OCTOPUS_ADMIN_PASSWORD:-}" ]]; then
        read -rsp 'Contraseña inicial (mínimo 12 caracteres): ' OCTOPUS_ADMIN_PASSWORD
        echo
    fi
    export OCTOPUS_ADMIN_LOGIN OCTOPUS_ADMIN_PASSWORD
fi
echo "Octopus Board · $listen"
exec dotnet "$directory/Octopus.Board.dll" --urls "$listen" --contentRoot "$directory"
