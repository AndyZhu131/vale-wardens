# Development instructions

## Working practices

- Follow the repository's existing conventions and keep changes focused on the requested work.
- Write code, identifiers, and code comments in English. Localized player-facing text and human-facing documentation may use other languages.
- Write all model-facing system prompts, observations, scenario text, action descriptions, and inter-agent messages in English.
- Use Python or portable shell for commands and scripts intended for Andy; do not require PowerShell.
- Add meaningful unit tests for each feature and regression tests for bug fixes. Run relevant checks and report any failures or blocked verification.
- Protect secrets and personal data; inspect staged changes before committing or publishing.

## Git workflow

- Create a focused commit after completing and verifying each independent unit of work. Do not include unrelated or pre-existing changes.
- Use English Conventional Commit messages, such as `feat: add guardian goal selection` or `docs: describe the world systems`.
- For larger features, create a focused feature branch and open a pull request for review. Describe the behavior, tests, and material risks; do not merge without authorization.
- Do not rewrite shared branch history. Ask before destructive Git operations.

## Communication

- Evaluate design proposals objectively, including limitations and tradeoffs, before recommending a direction.
- Report the important findings first and distinguish verified behavior from plans and hypotheses.
