<#
.SYNOPSIS
  Builds the images of the API, the workers, the migration tool (F3 step 12c), the seeding tool and the load generator (F5).
.DESCRIPTION
  Uses the SDK's container publish (no Dockerfile): `dotnet publish -t:PublishContainer` writes to the
  local Docker daemon. The base images are pinned by digest (docs/versions.md); the images run as the
  non-root `app` user of those bases. Each image gets the tags `local` (what deploy/compose.h.yml
  uses) and the short hash of the commit it was built from, so a result can name its build.
  Run from the repository root:  powershell -File scripts/build-images.ps1
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'

# Keep in step with docs/versions.md.
$aspnet  = 'mcr.microsoft.com/dotnet/aspnet@sha256:aac50ceef10391e78a899e3d2ccd00bbafa2dcb56ccf4586cbccf00edb84fc21'
$runtime = 'mcr.microsoft.com/dotnet/runtime@sha256:0a0e20d12b84b081fb737fddb92d8d205edce9ac2dc62796d2aab30f03804498'

$commit = (git rev-parse --short HEAD).Trim()
# Results of runs not yet committed are not changes to the code.
if (git status --porcelain -- . ':(exclude)results') { $commit = "$commit-dirty" }

$images = @(
  @{ Project = 'src/Parking.Api';         Repository = 'parking-api';      Base = $aspnet },
  @{ Project = 'src/Parking.Workers';     Repository = 'parking-workers';  Base = $runtime },
  @{ Project = 'tools/Parking.Migrator';  Repository = 'parking-migrator'; Base = $runtime },
  # aspnet, not runtime: the shared personal data encryption needs the ASP.NET framework, and the
  # same base as the API gives the same Data Protection.
  @{ Project = 'tools/Parking.Seeder';    Repository = 'parking-seeder';   Base = $aspnet },
  # The load generator (F5, step 8): the simulator's code and NBomber, no ASP.NET framework.
  @{ Project = 'load/Parking.LoadTests';  Repository = 'parking-loadgen';  Base = $runtime }
)

foreach ($image in $images) {
  Write-Host "Building $($image.Repository) from $commit"
  dotnet publish $image.Project -c Release -t:PublishContainer `
    "-p:ContainerBaseImage=$($image.Base)" `
    "-p:ContainerRepository=$($image.Repository)" `
    "-p:ContainerImageTag=local"
  if ($LASTEXITCODE -ne 0) { throw "Publishing $($image.Repository) failed." }
  docker tag "$($image.Repository):local" "$($image.Repository):$commit"
  if ($LASTEXITCODE -ne 0) { throw "Tagging $($image.Repository) failed." }
}
