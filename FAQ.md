# Frequently asked questions

## Do I need an API key to use Claupet?

No. Claupet drives the agent CLIs you already use, so sign in with each provider CLI first. If a session fails to start, check that the same CLI works in a plain terminal before changing Claupet settings.

## Which branch should a pull request target?

Target `development`. The `main` branch only receives merges from `development`, so a pull request opened against `main` will be asked to retarget.

## How do I build and test locally?

Install the .NET SDK version pinned in `global.json`, then build and run the test project from the repository root. If the SDK version does not match, install the pinned version instead of editing `global.json` in your pull request.

## Where is my session and memory data stored?

Claupet keeps its local state on your machine. Before sharing logs or screenshots in an issue, remove prompts, file paths, tokens, and memory contents that you do not want public.

## A provider session will not start. What should I check?

1. Run the provider CLI by itself in a terminal and confirm that you are signed in.
2. Check that the CLI is on your PATH.
3. Restart Claupet and try a new session.
4. If it still fails, open an issue with your operating system, Claupet version, provider name, and the exact error with secrets removed.

## Where should security problems go?

Follow `SECURITY.md` and report them privately instead of opening a public issue.
