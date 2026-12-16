# Publishing NuGet packages

The **Publish NuGet packages** workflow is started manually from the GitHub Actions tab. Select one package or **All**. When publishing all packages, they are published in dependency order:

1. `Stardust.Paradox.Data.Annotations`
2. `Stardust.Paradox.Data`
3. `Stardust.Paradox.Data.Providers.Gremlin`
4. `Stardust.Paradox.Data.InMemory`
5. `Stardust.Paradox.Data.Linq`

The obsolete `Stardust.Paradox.Data.Providers.CosmosDb` package is intentionally excluded. Versions come from each project's own metadata; the workflow does not change them or apply a shared version. Review and commit version changes and package release notes before running it.

## Configure trusted publishing

1. In GitHub repository settings, create an environment named `nuget`. Configure deployment branch/tag restrictions and, where available, required reviewers before enabling publication. An automatically created environment has no protection rules by default.
2. In [NuGet.org Trusted Publishing](https://www.nuget.org/account/TrustedPublishing), create a GitHub Actions policy under an account or organization that owns the packages. Set **Repository Owner** to `JonasSyrstad`, **Repository** to `Stardust.Paradox`, **Workflow File** to `publish-nuget.yml` (filename only), and **Environment** to `nuget`. Configure policy scope to allow publishing new versions of each of the five package IDs listed above, excluding the obsolete provider. If package ownership differs, the selected NuGet identity and its policy must be authorized for every package you intend to publish.
3. Add a GitHub Actions environment secret named `NUGET_USER` in the `nuget` environment. Its value is the NuGet.org profile username used for the trusted policy, not an email address. No long-lived NuGet API key is required. After a successful trusted publish, remove any old `NUGET_API_KEY` GitHub secret and revoke its NuGet.org key if it is no longer needed.

The publish job alone requests `id-token: write`. After environment approval, `NuGet/login` exchanges the GitHub OIDC token for a temporary NuGet API key immediately before the push. See the [official trusted publishing instructions](https://learn.microsoft.com/nuget/nuget-org/trusted-publishing).

## Release

1. Merge the changes and run **Publish NuGet packages** from the intended branch or tag with **package** set to the desired package (or **All**) and **dry_run** enabled. Review the test results and the `nuget-packages` artifact. The workflow tests the InMemory and LINQ projects, packs only the selection in Release mode, and validates package IDs and versions. Live Cosmos DB integration tests are not run by this workflow.
2. Check the generated package's dependency versions in the artifact. When publishing a single package, ensure its required Stardust dependencies are already available on NuGet.org; project references use the versions in the selected commit, even if those dependencies are not selected for publication. The workflow does not check dependency availability.
3. Run the workflow again for the same commit and package selection with **dry_run** disabled to publish to NuGet.org. The workflow checks the selected package versions before pushing any; an existing version causes it to fail unless explicitly permitted. NuGet.org package versions are immutable, so bump versions that have already been published.

A failed push may leave an incomplete release because package pushes are not atomic. After checking the run output and NuGet.org, retry the same commit and package selection with **allow_existing** enabled to skip versions that were already published. This option does not verify that existing packages match the current build; use it only after confirming they belong to the same release. A failed symbol upload may require separately publishing the `.snupkg` from the artifact.

The default dry run skips the publish job and needs no NuGet credentials or environment approval. Both dry and publishing runs upload the generated packages, symbol packages, and a manifest as an Actions artifact. The temporary API key is exposed only to the publication step. Restrict who can modify the workflow and environment settings.
