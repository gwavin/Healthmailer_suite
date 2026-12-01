# Recipient list template

`recipients.csv` is an empty header-only template. It is not a live recipient list.

Copy `recipients.example.csv` or this header into the handoff share as:

    <HandoffRoot>\recipients\recipients.csv

and replace the example rows with the approved directory before go-live. Example addresses use the `example.invalid` domain and must not be used in production.

The installer does not create or overwrite the share list. IT owns that file and its ACLs. See `docs/RECIPIENTS.md`.
