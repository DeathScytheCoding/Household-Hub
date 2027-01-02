#!/bin/sh
# Run the checks that need no containers, the same ones as the workflow, before a push (docs/CI.md).
# "check.sh docs" is for a change to documents only.
set -eu

cd "$(dirname "$0")/../.."

if [ "${1:-full}" = docs ]; then
    base="${2:-origin/development}"
    git diff --check "$base...HEAD"
    # A document can hold a password as easily as code can, so this check is not optional.
    if ! command -v gitleaks >/dev/null 2>&1; then
        echo "check.sh: install gitleaks to scan for secrets (https://github.com/gitleaks/gitleaks)." >&2
        exit 1
    fi
    gitleaks git --redact --no-banner --log-opts="$base..HEAD" .
    exit 0
fi

dotnet restore HouseholdHub/HouseholdHub.csproj --locked-mode
dotnet run --project tests/HouseholdHub.AuthorizationChecks.csproj --configuration Release
dotnet test tests/recurrence-checks/HouseholdHub.RecurrenceChecks.csproj --configuration Release
python3 -m unittest discover -s tests -p 'test_*.py'
python3 scripts/code_style.py check
dotnet build HouseholdHub/HouseholdHub.csproj --configuration Release -p:SecurityAnalysis=true
