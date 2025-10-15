#!/usr/bin/env bash
set -e

if [ -z "$1" ]; then
  echo "Usage: $0 \"<query>\""
  exit 1
fi

AUTH_TOKEN=$(cat ./.auth_token)
QUERY="$1"

http -A bearer -a "$AUTH_TOKEN" http://localhost:3001/api/agent/ask query="$QUERY"
