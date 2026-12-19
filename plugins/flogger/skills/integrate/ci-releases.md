# Releases from CI

Flogger lists a release on the project's **Releases** page when CI reports a deploy, or when an error
first arrives tagged with a new version. Reporting from CI shows every deploy, even ones with no errors.

API: `POST https://flogger.persol-enterprise.com/api/v1/projects/{projectId}/releases`
with header `X-Flogger-Api-Key: <API key>` and body
`{"version": "...", "commitSha": "...", "url": "...", "environment": "production"}`.
It is idempotent per version: reporting the same version again (API and UI from one commit) updates it.
Returns 201 when created, 200 when updated.

Rules:

- `version` must equal the release the SDKs send (the image tag or short sha), or issues won't link to it.
- Run the step **after** the deploy's health check passes.
- **Skip** when the secret or variable is missing, and never fail the deploy if Flogger is unreachable.
- The API key is a **secret**; the project id is a plain variable.

## GitHub Actions

Add as the last step of each deploy job (`VERSION` from whatever computes the image tag):

```yaml
      # Lists this deploy on Flogger's Releases page. Skipped until the secret and variable are set;
      # a Flogger outage never fails the deploy.
      - name: Report deploy to Flogger
        env:
          FLOGGER_API_KEY: ${{ secrets.FLOGGER_API_KEY }}
          FLOGGER_PROJECT_ID: ${{ vars.FLOGGER_PROJECT_ID }}
          VERSION: ${{ needs.build-and-push.outputs.image_tag }}
        run: |
          if [ -z "$FLOGGER_API_KEY" ] || [ -z "$FLOGGER_PROJECT_ID" ]; then
            echo "FLOGGER_API_KEY or FLOGGER_PROJECT_ID not set; skipping."
            exit 0
          fi
          body=$(printf '{"version":"%s","commitSha":"%s","url":"%s","environment":"production"}' \
            "$VERSION" "$GITHUB_SHA" "$GITHUB_SERVER_URL/$GITHUB_REPOSITORY/commit/$GITHUB_SHA")
          curl -fsS --max-time 20 -o /dev/null -w "Flogger release $VERSION: HTTP %{http_code}\n" \
            -X POST "https://flogger.persol-enterprise.com/api/v1/projects/$FLOGGER_PROJECT_ID/releases" \
            -H "X-Flogger-Api-Key: $FLOGGER_API_KEY" -H "Content-Type: application/json" -d "$body" \
            || echo "::warning::Could not report the release to Flogger."
```

The user adds `FLOGGER_API_KEY` under Settings → Secrets and variables → Actions → **Secrets →
Repository secrets**, and `FLOGGER_PROJECT_ID` under the **Variables** tab.

## GitHub Actions with many environments

When one workflow deploys the same build to several environments, put the step in a reusable workflow
and call it after each deploy job, with the environment name the services use:

```yaml
# .github/workflows/_report-flogger-release.yml
on:
  workflow_call:
    inputs:
      environment: { required: true, type: string }
jobs:
  report:
    runs-on: ubuntu-latest
    steps:
      - env:
          FLOGGER_API_KEY: ${{ secrets.FLOGGER_API_KEY }}
          PROJECT_ID: ${{ vars.FLOGGER_PROJECT_ID }}
          ENVIRONMENT: ${{ inputs.environment }}
        run: |
          if [ -z "$FLOGGER_API_KEY" ] || [ -z "$PROJECT_ID" ]; then
            echo "::warning::FLOGGER_API_KEY or FLOGGER_PROJECT_ID not set; skipping."; exit 0
          fi
          version="${GITHUB_SHA::7}"   # short for the Releases page; the full commit goes in commitSha
          body=$(jq -n --arg v "$version" --arg c "$GITHUB_SHA" --arg e "$ENVIRONMENT" \
            --arg u "$GITHUB_SERVER_URL/$GITHUB_REPOSITORY/actions/runs/$GITHUB_RUN_ID" \
            '{version: $v, commitSha: $c, environment: $e, url: $u}')
          # 409 means another environment reported the same release at the same moment: try again.
          for attempt in 1 2 3; do
            status=$(curl -sS --max-time 30 -o /dev/null -w "%{http_code}" -X POST \
              "https://flogger.persol-enterprise.com/api/v1/projects/$PROJECT_ID/releases" \
              -H "X-Flogger-Api-Key: $FLOGGER_API_KEY" -H "Content-Type: application/json" -d "$body") || status=000
            case "$status" in 200|201) echo "Flogger release $version ($ENVIRONMENT): HTTP $status"; exit 0;; esac
            case "$status" in 409|000|5*) sleep $((attempt * 5));; *) break;; esac
          done
          echo "::warning::Could not report the release to Flogger (HTTP $status)"
```

```yaml
# in the deploy workflow, once per deploy job
  report-deploy-staging:
    needs: deploy-staging
    uses: ./.github/workflows/_report-flogger-release.yml
    with: { environment: staging }
    secrets: inherit
```

The version here is the short commit, so the services must report the same: publish with
`-p:InformationalVersion=${GITHUB_SHA::7}` (see [dotnet.md](dotnet.md#settings-from-vault-or-another-flat-key-store)).
If the build computes its own version (for example a semver tag), pass it in as an input instead and use
it in both places. If the workflow has `paths-ignore`, add any Flogger readme you write to it, so a
docs change doesn't deploy.

## Azure DevOps Pipelines

Secret variables are not exposed to scripts automatically; map them through `env:`.

```yaml
- bash: |
    if [ -z "$FLOGGER_API_KEY" ] || [ -z "$FLOGGER_PROJECT_ID" ]; then
      echo "FLOGGER_API_KEY or FLOGGER_PROJECT_ID not set; skipping."
      exit 0
    fi
    body=$(printf '{"version":"%s","commitSha":"%s","url":"%s","environment":"production"}' \
      "$VERSION" "$(Build.SourceVersion)" "$(Build.Repository.Uri)/commit/$(Build.SourceVersion)")
    curl -fsS --max-time 20 -o /dev/null -w "Flogger release $VERSION: HTTP %{http_code}\n" \
      -X POST "https://flogger.persol-enterprise.com/api/v1/projects/$FLOGGER_PROJECT_ID/releases" \
      -H "X-Flogger-Api-Key: $FLOGGER_API_KEY" -H "Content-Type: application/json" -d "$body" \
      || echo "##vso[task.logissue type=warning]Could not report the release to Flogger."
  displayName: Report deploy to Flogger
  condition: succeeded()
  env:
    FLOGGER_API_KEY: $(FLOGGER_API_KEY)        # secret variable (lock icon) or variable group
    FLOGGER_PROJECT_ID: $(FLOGGER_PROJECT_ID)
    VERSION: $(imageTag)                       # the variable that holds the deployed version
```

If `FLOGGER_API_KEY` is not defined at all, `$(FLOGGER_API_KEY)` is passed through literally; check for
that too if the pipeline may run without it: `case "$FLOGGER_API_KEY" in '$('*|'') exit 0;; esac`.

## Runs waiting for approval

With environment approvals, every merge leaves a run waiting at the next gate. A newer run for the same
workflow can sit in `pending` behind an older one that is still `waiting`. The newer run already holds
the older changes, so the old one can be cancelled (`gh run cancel <id>`), with the user's agreement.
Never approve a gate yourself.

## After adding the secret

A GitHub **re-run** of an earlier run may still skip the step. Start a fresh run instead
(`gh workflow run "<workflow name>" --ref <branch>`, or Actions → Run workflow) and look for
`Flogger release <version>: HTTP 201` in the step log.
