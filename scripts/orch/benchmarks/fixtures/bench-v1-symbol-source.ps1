# Synthetic source fixture for bench-v1-symbol-evidence; not copied from the project.
# synthetic fixture line 02
# synthetic fixture line 03
# synthetic fixture line 04
# synthetic fixture line 05
# synthetic fixture line 06
# synthetic fixture line 07
# synthetic fixture line 08
# synthetic fixture line 09
# synthetic fixture line 10
# synthetic fixture line 11
$state = Get-OrchChatState -Root $fixtureRoot # call site, not declaration
# synthetic fixture line 13
# synthetic fixture line 14
# synthetic fixture line 15
# synthetic fixture line 16
# synthetic fixture line 17
# synthetic fixture line 18
# synthetic fixture line 19
# synthetic fixture line 20
# synthetic fixture line 21
# synthetic fixture line 22
# synthetic fixture line 23
# synthetic fixture line 24
# synthetic fixture line 25
# synthetic fixture line 26
# Search mention: Get-OrchChatState is called by the fixture consumer.
# synthetic fixture line 28
# synthetic fixture line 29
# synthetic fixture line 30
# synthetic fixture line 31
# synthetic fixture line 32
# synthetic fixture line 33
# synthetic fixture line 34
# synthetic fixture line 35
# synthetic fixture line 36
# synthetic fixture line 37
# synthetic fixture line 38
# synthetic fixture line 39
function Get-OrchChatState {
    param([string] $Root)
    return @{ Root = $Root }
}
