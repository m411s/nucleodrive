# Security policy

## Supported versions

NucleoDrive is developed on `main`. Security fixes go into `main` and the next release. Older releases don't get
fixes, so please update to the latest one.

## Reporting a vulnerability

**Please don't open a public issue for security problems.**

Report them privately on GitHub: open the repository's **Security** tab and choose **Report a vulnerability**
([direct link](https://github.com/m411s/nucleodrive/security/advisories/new)). Only the maintainer can see the report.

Please include:

- what an attacker could do, and what they need for it (e.g. a crafted file name on Drive, a shared folder,
  another user on the same computer);
- steps to reproduce, and the NucleoDrive version (Settings › About) and distribution;
- a proof of concept if you have one. Use a test account, never someone else's data.

What to expect: NucleoDrive is a volunteer project, so these are goals, not guarantees.

- an acknowledgement within 7 days;
- an assessment and a plan within 14 days;
- a fix released as soon as practical, and a GitHub security advisory crediting you (unless you'd rather
  not be named).

Please give us a reasonable time to release a fix before you disclose the issue publicly. 90 days is the
default; tell us if you need a different timeline.

## Scope

In scope: NucleoDrive's own code in this repository. That covers the app, the background service, `nucleodrivectl`,
the sync engine, `install.sh`, `uninstall.sh`, the packages, and the GitHub workflows. Examples:

- content on Drive (names, folder structures, shared folders) making NucleoDrive read, write, move or delete
  anything outside your sync folder, or run anything;
- another user on the same computer controlling the service or reading your configuration;
- NucleoDrive installing or running an unverified program.

Out of scope, please report these elsewhere:

- **Proton Drive, Proton's servers and the `proton-drive` CLI**: report them to Proton through its
  [bug bounty programme](https://proton.me/security/bug-bounty);
- problems that need malware already running as your user, or root access.

## More information

The [security review](docs/security-review.md) has the threat model, existing controls, past findings and proposed
improvements. What NucleoDrive stores and sends is described in [PRIVACY.md](PRIVACY.md).
