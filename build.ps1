$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    dotnet build src/AutoCAD/KotNode.AutoCAD.csproj -c Release -m:1 -p:BuildInParallel=false
    if ($LASTEXITCODE -ne 0) { throw 'Plugin build failed' }
    dotnet build tests/KotNode.Tests.csproj -c Release -m:1 -p:BuildInParallel=false
    if ($LASTEXITCODE -ne 0) { throw 'Test build failed' }
    dotnet tests/bin/Release/net8.0/KotNode.Tests.dll
    if ($LASTEXITCODE -ne 0) { throw 'Core tests failed' }
    New-Item -ItemType Directory -Path plugin -Force | Out-Null
    Copy-Item src/AutoCAD/bin/Release/net48/KotNode.AutoCAD.dll plugin -Force
    Copy-Item src/Core/bin/Release/net48/KotNode.Core.dll plugin -Force
    Copy-Item src/AutoCAD/bin/Release/net48/KotNode.AutoCAD.pdb plugin -Force
    Copy-Item src/Core/bin/Release/net48/KotNode.Core.pdb plugin -Force
    Copy-Item docs/USER_GUIDE_RU.md plugin/README_RU.md -Force
    Copy-Item docs/UI_UX_AUDIT_RU.md plugin/UI_UX_AUDIT_RU.md -Force
    Copy-Item docs/REVIEW_0_3_0_RU.md plugin/REVIEW_0_3_0_RU.md -Force
    Copy-Item docs/REVIEW_0_3_[3-9]_RU.md plugin -Force
    Copy-Item docs/AUTOCAD_GEOMETRY_CHECK_RU.md plugin/TEST_AUTOCAD_RU.md -Force
    Copy-Item docs/GEOMETRY_CHECKPOINT_RU.md plugin/GEOMETRY_STATUS_RU.md -Force
    Copy-Item docs/REVIEW_0_3_10_RU.md plugin/REVIEW_0_3_10_RU.md -Force
    Copy-Item docs/PARAMETERS_AND_GRIDS_RU.md plugin/PARAMETERS_AND_GRIDS_RU.md -Force
    Copy-Item docs/REBAR_FORMULAS_RU.md plugin/REBAR_FORMULAS_RU.md -Force
    Copy-Item docs/GIRDER_BRACE_RU.md plugin/GIRDER_BRACE_RU.md -Force
    Copy-Item docs/BRACE_SLAB_TUTORIAL_RU.md plugin/BRACE_SLAB_TUTORIAL_RU.md -Force
    Copy-Item docs/views-node-slab.md plugin/NODE_DRAFTING_RU.md -Force
    Copy-Item docs/RD_FAMILIES_PLAN_RU.md plugin/RD_FAMILIES_PLAN_RU.md -Force
    Copy-Item assets/knot.svg plugin/knot.svg -Force
    Copy-Item docs/prototype/preview.png plugin/preview.png -Force
    Write-Host 'Ready: plugin/KotNode.AutoCAD.dll. Load with NETLOAD in AutoCAD 2021.'
} finally { Pop-Location }
