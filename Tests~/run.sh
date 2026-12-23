#!/bin/sh
# Runs the SDK against a mock of the SideQuest game API, on a stand-in for the
# engine (Engine.cs): no Unity needed, only python3 and the .NET SDK.
set -eu
cd "$(dirname "$0")"

fifo="$(mktemp -u)"
mkfifo "$fifo"
python3 mock_server.py >"$fifo" &
server=$!
trap 'kill $server 2>/dev/null; rm -f "$fifo"' EXIT
read -r MOCK_API_URL <"$fifo"
export MOCK_API_URL

dotnet run --project SideQuest.Tests.csproj -v quiet
