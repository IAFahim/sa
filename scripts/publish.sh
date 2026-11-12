#!/usr/bin/env bash
set -euo pipefail

workspace=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd -P)
repository=IAFahim/sa
repository_url=https://github.com/IAFahim/sa.git

gh api user --jq .login >/dev/null

if gh repo view "$repository" --json nameWithOwner --jq .nameWithOwner >/dev/null 2>&1; then
    if git -C "$workspace" remote get-url origin >/dev/null 2>&1; then
        existing_url=$(git -C "$workspace" remote get-url origin)
        case "$existing_url" in
            "$repository_url"|https://github.com/IAFahim/sa|git@github.com:IAFahim/sa.git) ;;
            *) printf 'Refusing to push to unexpected origin: %s\n' "$existing_url" >&2; exit 1 ;;
        esac
    else
        git -C "$workspace" remote add origin "$repository_url"
    fi
    git -C "$workspace" push --set-upstream origin main
else
    gh repo create "$repository" --private --description 'SA animation workspace: Unity runtime, motion libraries, and in-between generation as Git submodules.' --source "$workspace" --remote origin --push
fi
