# Security and privacy

## Reporting a vulnerability

Do not post credentials, private ticket content, printer addresses, or personal logs in public issues. Report sensitive problems privately to the fork maintainer through a private contact channel they publish. This repository does not currently advertise a dedicated security contact or a supported-version policy.

## Safe local operation

Keep the HTTP connector limited to localhost unless network printing is required. Review connector access settings before exposing it beyond your PC. Do not expose the print endpoint directly to the internet.

Printer jobs, template variables, images, local settings, and request histories may contain personal information. Review and redact diagnostics before sharing them.

## Before publishing

- Review `git diff --cached` and `git status` before committing.
- Keep signing keys, credentials, local settings, application databases, logs, and build outputs outside Git.
- Check commit author name and email with `git var GIT_AUTHOR_IDENT`. Use a GitHub-provided no-reply address if desired.
- Review screenshots for private ticket content and identifying information.
- Run a dedicated secret scanner against the full Git history before a first public release. Text searches are not a guarantee that history is free of secrets.
- Resolve dependency security warnings before distributing a release. Microsoft.Data.Sqlite has been updated to 11.0.1 to replace the previously vulnerable SQLite dependency chain. Re-run the transitive NuGet vulnerability audit when updating dependencies.

Removing a file from the Git index does not remove older copies from commit history. If a real secret has ever been committed, revoke it first and arrange a history cleanup before publication.