# Required GitHub repository settings

The repository must use a protected `main` branch with these rules:

- require a pull request before merging;
- require at least one approving review;
- dismiss stale approvals when new commits are pushed;
- require all conversations to be resolved;
- require the status check `generated-acceptance-pr-merged` and the existing `.NET CI / dotnet test` check;
- require branches to be up to date before merging;
- disable direct pushes and force pushes for everyone except administrators;
- disable merge commits if a linear history is preferred.

The generated PR is identified by the marker
`generated-acceptance-pr-for: <main PR number>`. The bridge secret
`DOCUMENT_TO_SPECS_BRIDGE_URL` must point to the service that invokes the
`document-to-specs` plugin and writes `specifications/` plus
`acceptance-cases.json` to the requested output directory.

The plugin bridge must also run the Postman collection and publish its result
as a required check before the generated PR can be merged.
