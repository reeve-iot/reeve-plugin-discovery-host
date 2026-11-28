# Third-party notices

Reeve Discovery Host is under the MIT licence in [LICENSE](LICENSE). `tools/third-party-notices/licenses/` holds the
standard texts of the Apache 2.0 and MIT licences, which the notices generator reproduces for packages that name a
licence without shipping its text.

Each released artefact carries a notices file that its build generates. It lists the third-party packages the
artefact ships, with their version and licence, and reproduces each licence or notice text once:

| Artefact | Notices file |
|---|---|
| Scanner image | `/app/THIRD-PARTY-NOTICES.md` |
| Plugin OCI artifact | `net11.0/THIRD-PARTY-NOTICES.md` in the plugin layer |

The generator is [tools/third-party-notices/ThirdPartyNotices.targets](tools/third-party-notices/ThirdPartyNotices.targets),
imported by every project that sets `<ReeveThirdPartyNotices>publish</ReeveThirdPartyNotices>`. Reeve's own packages
are not listed, and the plugin's file lists only the packages that `reeve-plugindev pack` keeps in the layer. Both
artefacts currently ship only Reeve's own packages, so both files say that they ship no third-party packages.

A publish fails when a shipped package carries no licence text and names no licence the generator has a text for, or
names a licence that needs a copyright notice and gives none. Declare such a package's licence or copyright by hand as
a `ReeveThirdPartyPackageLicence` item in `Directory.Build.targets`.

The scanner image also lists every operating system package of its base image, `mcr.microsoft.com/dotnet/aspnet`,
in `/usr/share/doc/reeve/OS-PACKAGES.md`, with binary and source versions, each copyright file, the common licence
texts and a written offer for the source code of the GPL and LGPL packages. The image build fails when a package has
no copyright file. The .NET runtime that comes with the base image keeps its own licence and notices in
`/usr/share/dotnet/LICENSE.txt` and `/usr/share/dotnet/ThirdPartyNotices.txt`. The image carries the project's licence
at `/usr/share/licenses/reeve/LICENSE`.
