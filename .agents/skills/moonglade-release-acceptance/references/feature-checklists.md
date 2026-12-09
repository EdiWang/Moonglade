# Feature-specific release checks

Use the acceptance sections in the current Moonglade `src/Tests/README.md` as the checklist source. Apply the scenarios supported by the baseline and target versions. Use `database/README.md` for script selection and recovery.

## Owner and collaborator accounts

- Cover the fresh owner setup gate, rejection of invalid setup, TOTP required and optional, setup and sign-in across restart, credential changes, authenticator reset and re-enrollment, and direct authorized and unauthorized links. For legacy cutover paths through script 7, check that the owner ID and public profile survive and that the old session cannot enter admin.
- For a script 13 upgrade, compare the owner ID, local sign-in and TOTP, profile and avatar, existing OIDC binding, activity records, Data Protection keys and unrelated records. Recheck the identities after script rerun and restart. Test a synthetic provider against a restored isolated instance if OIDC continuity is in scope. Record any authorized live-provider checks separately.
- Provision two collaborators. Exercise forced password change, applicable TOTP, remembered-device trust, disable/re-enable, slot reuse and preserved activity attribution. Use independent sessions to verify content access, owner-only pages and APIs, restore permissions and permanent deletion restrictions. Follow the current runtime checklist for publishing, pages, images, taxonomy and moderation, including the public output and isolated reply email when applicable.
- If the collaborator permission-matrix link in the checklist is missing, trace intended access through the current authorization declarations and the tests in `src/Tests/Moonglade.Web.Tests/Controllers/CollaboratorAccessHttpTests.cs`. The historical **Permission matrix** is available locally with `git show 2d47f78035fe012780c5e88fe751e303c233d3b0:docs/tasks/collaborator-accounts-plan.md` when that commit is available. Use it as a starting checklist and verify expectations against current repository contracts.

## Widget Composer

- Rehearse script 12 on a representative legacy collection. Check region and order, identities, content, enabled state and UTC values after the first run, after a repeat, and after a repeat with target-side edits. Include empty collections and ordering ties where relevant. Use the current conversion contract in `database/README.md` for expected results.
- Use the script 12 fixture guidance in `moonglade-db-upgrade` if the linked synthetic fixture is missing. Record the fixture source and expected output.
- Exercise complete collection saves, actual transactional behavior, last-save-wins, authorization and antiforgery, nonpersisting preview, preview/public parity, cache and activity. Compare 1440 and 1920 CSS-pixel widths, short windows, all supported resource cultures, light/dark themes and sidebar placements. Check long, empty and disabled content and keyboard movement alternatives. Bring the test tab to the foreground when verifying native keyboard scrolling.
