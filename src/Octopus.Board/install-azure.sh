#!/bin/sh
set -eu
apt-get update
apt-get install -y --no-install-recommends ca-certificates curl gnupg
mkdir -p /etc/apt/keyrings
curl -fsSL https://packages.microsoft.com/keys/microsoft.asc -o /tmp/microsoft.asc
gpg --dearmor -o /etc/apt/keyrings/microsoft.gpg /tmp/microsoft.asc
echo "deb [arch=$(dpkg --print-architecture) signed-by=/etc/apt/keyrings/microsoft.gpg] https://packages.microsoft.com/repos/azure-cli/ noble main" > /etc/apt/sources.list.d/azure-cli.list
apt-get update
apt-get install -y --no-install-recommends azure-cli
AZURE_EXTENSION_DIR=/opt/azure-extensions az extension add --name azure-devops --only-show-errors
chmod -R a+rX /opt/azure-extensions
rm -rf /var/lib/apt/lists/*
