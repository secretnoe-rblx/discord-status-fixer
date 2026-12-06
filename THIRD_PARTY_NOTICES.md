# Third-party notices

StatusFixer itself is licensed under the MIT License (see `LICENSE`).

## Vencord / Vencord Web

The desktop installer downloads and builds [Vencord](https://github.com/Vendicated/Vencord).
The prebuilt browser extensions and userscript in `browser/` bundle Vencord Web.

Vencord is licensed under the **GNU General Public License v3.0**. A copy of the
license is included in [`third_party/Vencord-LICENSE`](third_party/Vencord-LICENSE).
The corresponding Vencord source code is available at
<https://github.com/Vendicated/Vencord> and is also downloaded by `install.ps1`.

## Icons and services

- Common app icons are loaded from the public
  [homarr-labs/dashboard-icons](https://github.com/homarr-labs/dashboard-icons)
  project through jsDelivr.
- Icon normalization uses [wsrv.nl](https://wsrv.nl/).
- Icons extracted from executables may be uploaded to
  [pomf2.lain.la](https://pomf2.lain.la/) so Discord's image proxy can display
  them. Only the icon PNG is uploaded.
- Generated fallback icons use [DiceBear](https://www.dicebear.com/).

These services are not affiliated with StatusFixer. Their availability and terms
are outside the control of this project.
