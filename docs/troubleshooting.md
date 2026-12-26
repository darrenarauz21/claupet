# Troubleshooting

Use this guide when Claupet cannot start a session, a provider is unavailable, token usage looks wrong, or the terminal and desktop views disagree.

## Record the context first

- Note the Claupet version or commit, operating system, .NET SDK version and whether you used the CLI or desktop app.
- Name the provider and model, without sharing API keys, session tokens or private prompts.
- Say whether the problem affects one session, one provider or every agent.
- Reduce the case to the smallest command or session that still fails.

## A provider or local model does not connect

- Confirm the provider CLI or local model server works outside Claupet first.
- Check that the configured endpoint, model name and credential environment variable match the provider you selected.
- For local models, verify the server is listening on the expected address and that the model is loaded before starting a session.
- Note whether the error is authentication, connection refused, a timeout or a model that was not found.

## Sessions, memory or token counts look wrong

- Check that you reopened the intended workspace and session, especially after switching branches or directories.
- Compare the provider response and Claupet usage view for the same session and time window.
- Restart one session at a time and record whether persistent memory, parallel agents or a specific provider is required to reproduce the problem.
- Remove private prompts and file contents from any transcript you attach.

## Build or desktop startup problems

- Confirm the SDK matches `global.json` and rebuild from a clean checkout if package restore looks inconsistent.
- Include the first build or startup error, not only the final summary.
- Say whether the CLI works when the desktop app does not, or the reverse.

## Reporting a problem

Include the version, run mode, provider, operating system, expected behaviour, actual behaviour and first relevant error lines. Follow SECURITY.md for vulnerabilities or credential exposure.
