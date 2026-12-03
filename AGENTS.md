# Repository commit messages

Use Conventional Commit titles for every commit you create in this repository:

`type(optional-scope): imperative summary`

Use a lowercase type (`build`, `chore`, `ci`, `docs`, `feat`, `fix`, `perf`, `refactor`, `revert`, `style`, or `test`), a lowercase imperative summary, and no final period. Keep the title at or under 72 characters. After a blank line, include at least one `- ` bullet describing completed work in past tense. Start each bullet with a past tense verb, such as `Added`, `Fixed`, `Updated`, `Ran`, or `Wrote`. Put any issue references in a bullet. Do not create title-only commits, including documentation and merge commits.

Example:

```text
fix: correct recurrence validation

- Fixed the stopped recurrence dashboard assertion.
- Ran the relevant recurrence tests.
```

Before committing, review the complete message. To enable the tracked hook and template in a new clone, run:

```sh
git config --local core.hooksPath .githooks
git config --local commit.template .gitmessage
```

Both settings are enabled in this checkout. The hook checks the title structure, blank separator, bullet structure, and common past tense verb forms. Review the wording yourself because a script cannot reliably judge grammar or whether a summary is imperative.
