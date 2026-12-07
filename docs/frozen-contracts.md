# Frozen contracts

The files below are contracts that other services, stored data or clients rely
on. Modifying, deleting or renaming a listed file needs a change request: an
issue titled "Change request: ..." that the owner has accepted, linked in the
pull request. Adding new files (for example a new migration or a new event) is
fine.

`scripts/gate.ps1` reads the list below. Keep one entry per line, in the form
``- `glob` : reason``. `**` matches any number of folders, `*` matches within one
folder.

- `src/**/Migrations/2*.cs` : applied EF Core migrations; databases already ran them
- `src/**/IntegrationEvents/Events/*.cs` : integration event records; other services deserialize them
- `src/**/*.proto` : gRPC contracts shared by the Basket API and its clients
- `src/Identity.API/Configuration/Config.cs` : Identity clients, scopes and API resources
