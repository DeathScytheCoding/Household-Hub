# PSScriptAnalyzer settings: braces on their own line and 4-space indents.
@{
    ExcludeRules = @(
        # The scripts are run by hand and talk to the person at the console.
        'PSAvoidUsingWriteHost',
        # Test helpers take a few well-known arguments in order, and change only the disposable test installation.
        'PSAvoidUsingPositionalParameters',
        'PSUseShouldProcessForStateChangingFunctions'
    )
    Rules = @{
        PSPlaceOpenBrace = @{
            Enable = $true
            OnSameLine = $false
            NewLineAfter = $true
            IgnoreOneLineBlock = $false
        }
        PSPlaceCloseBrace = @{
            Enable = $true
            NewLineAfter = $true
            IgnoreOneLineBlock = $false
            NoEmptyLineBefore = $true
        }
        PSUseConsistentIndentation = @{
            Enable = $true
            Kind = 'space'
            IndentationSize = 4
        }
        PSUseConsistentWhitespace = @{
            Enable = $true
        }
    }
}
