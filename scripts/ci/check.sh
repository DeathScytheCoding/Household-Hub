#!/bin/sh
# Run the checks that need no containers, the same ones as the workflow, before a push (docs/CI.md).
# "check.sh docs" is for a change to documents only.
set -eu

cd "$(dirname "$0")/../.."

if [ "${1:-full}" = docs ]; then
    git diff --check "${2:-origin/development}...HEAD"
    exit 0
fi

dotnet restore HouseholdHub/HouseholdHub.csproj --locked-mode
dotnet run --project tests/HouseholdHub.AuthorizationChecks.csproj --configuration Release
dotnet test tests/recurrence-checks/HouseholdHub.RecurrenceChecks.csproj --configuration Release
python3 -m unittest discover -s tests -p 'test_*.py'
python3 scripts/code_style.py check
dotnet build HouseholdHub/HouseholdHub.csproj --configuration Release -p:SecurityAnalysis=true
