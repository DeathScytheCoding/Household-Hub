# Language rules

The language rules of this project. Exceptions that the user approved are in the notes of [AGENTS.md](../../../AGENTS.md).

### C#

- Braces on their own line is the normal .NET style; `dotnet format` with the `.editorconfig` settings enforces it.
- Always use braces, even around a single statement.
- Classes, methods, properties, events and public fields: `PascalCase`. Interfaces start with `I`.
  Parameters and local variables: `camelCase`. Private fields: `_camelCase`. Constants: `PascalCase`.
- One type per file, named after the type. File-scoped namespaces (`namespace MyApp.Services;`).
- Nullable reference types on (`<Nullable>enable</Nullable>`). Treat warnings as errors.
- Every public type and member gets an XML doc comment (`/// <summary>`, `<param>`, `<returns>`, `<exception>`).
- Use `async`/`await` all the way down; never `.Result` or `.Wait()`.
- Use parameterized queries or an ORM; never build SQL with string interpolation.
- The version lives in the main `.csproj` (`<Version>X.Y.Z</Version>`), or in `Directory.Build.props` for multi-project solutions.
- Tests use xUnit in a separate `<Project>.Tests` project.

### Python

- Python has no braces, so the brace rules do not apply. Indentation is 4 spaces.
- Ruff formats and lints the code; its settings in `pyproject.toml` are the final word.
- Modules, functions and variables: `snake_case`. Classes: `PascalCase`. Constants: `UPPER_SNAKE_CASE`. Private names start with `_`.
- Type hints on every function parameter and return value.
- Every public module, class and function gets a docstring in Google style:

  ```python
  def load_settings(path: Path) -> Settings:
      """Load and validate the settings file.

      Args:
          path: Location of the TOML settings file.

      Returns:
          The parsed settings.

      Raises:
          SettingsError: If the file is missing or invalid.
      """
  ```

- The module docstring is the one-line file comment that every source file starts with.
- Use `pathlib` for paths, f-strings for formatting, and `logging` instead of `print` for anything other than command-line output.
- Never use `subprocess` with `shell=True` on outside input, and never `eval`, `exec` or `pickle` on outside data.
- Dependencies and the version live in `pyproject.toml` (`[project] version = "X.Y.Z"`).
- Tests use pytest and live in `tests/`, in files named `test_<module>.py`.
- Use a virtual environment in `.venv/`, which is ignored by git.

### JavaScript and TypeScript

- Opening braces go on their own line for functions, classes, methods, control statements, `try`/`catch` and arrow function bodies.
  Object literals, arrays and imports are not blocks: their `{` stays on the same line.
- Never put the value of a `return` on the next line. `return` followed by a new line returns `undefined`.
  Write `return {` on one line for object literals.
- Prettier is not used, because it cannot place braces this way. ESLint formats the code with `--fix`.
- Double quotes, semicolons always, trailing commas in multi-line lists.
- `const` by default, `let` only when the value is reassigned, never `var`. Always `===` and `!==`.
- Variables and functions: `camelCase`. Classes, types, interfaces and components: `PascalCase`. Constants: `UPPER_SNAKE_CASE`.
  File names: `kebab-case.ts`, except files that export a UI component, which use the component's `PascalCase` name.
- TypeScript runs with `"strict": true`. Do not use `any`; use `unknown` and narrow it. If `any` is truly needed, add a comment saying why.
- Every exported function, class and type gets a `/** ... */` doc comment with a one-line summary, `@param` for each parameter,
  `@returns`, and `@throws` where it applies. In TypeScript, do not repeat types in the doc comment; in JavaScript, include them (`@param {string} name`).
- Never insert untrusted text with `innerHTML`, `eval`, `new Function` or `document.write`.
- The version lives in `package.json` (`"version": "X.Y.Z"`). Use `npm version <x.y.z> --no-git-tag-version` to change it.
- Tests use Vitest unless the framework ships its own runner, and live next to the code as `<name>.test.ts` or in `tests/`.
- Commit the lock file of the package manager the project uses, and use only that package manager.

### Shell

- `shfmt -i 4 -ci` formats and ShellCheck lints. Shell has no braces after `if`, and `shfmt` keeps a function's `{` on the line of its
  name, so the brace rules do not apply.
- Quote every variable (`"$var"`). Start bash scripts with `set -euo pipefail`, and POSIX `sh` scripts with `set -eu`.
- Functions and local variables: `snake_case`. Environment variables: `UPPER_SNAKE_CASE`.
- Start each file with a comment that says what it is for. Never put a secret on a command line, where other processes can see it.

### PowerShell

- PSScriptAnalyzer formats and lints, with the settings in `PSScriptAnalyzerSettings.psd1`. Braces go on their own line.
  Exception: a script block passed as an argument (`ForEach-Object {`) keeps its `{` on the same line, because PowerShell needs it there.
- Functions: `Verb-Noun` with an approved verb. Parameters: `PascalCase`. Local variables: `camelCase`.
- Start scripts with `$ErrorActionPreference = 'Stop'`, and check `$LASTEXITCODE` after each external command.
- Functions and scripts get comment-based help (`.SYNOPSIS`). Never use `Invoke-Expression`.

### SQL

- No formatter is used. Keywords in upper case, names in `snake_case`, 4-space indents, one clause per line.
- Never edit a migration that has been merged. Add a new one with the next number in `scripts/migrations/`.
- Each migration must be safe to run again.

### CSS

- No formatter is used. Follow the style of `app.css` when changing it.
