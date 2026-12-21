# Offline OCR 5.5.3 — source and notices

This archive accompanies the separately packaged native OCR executable and libraries. `manifest.json` maps each native DLL to its exact binary package and corresponding source package. `content-manifest.json` records every included file's SHA-256 and size. All paths in these manifests are relative; all download inputs have public URLs and locked hashes.

The native OCR combination includes GPL-covered JBIG-KIT. Its exact 2.1 source permits GPL version 2 or later; the distribution route for this native combination uses GPLv3 while retaining Apache-2.0, LGPL, GCC exception, BSD, MIT, and other component grants and notices. The Tesseract engine and the selected language models retain their Apache-2.0 notices. This document does not relicense a separate application that invokes OCR.

## Finding the source

- `sources/mingw-w64-*.src.tar.zst`: exact MSYS2 source packages for 30 native DLLs. Each archive contains `PKGBUILD`, `.SRCINFO`, upstream source archives or Git objects, and build patches. Source package names in the native manifest are the mapping keys.
- `sources/gcc-mingw-w64_27.tar.xz`: Debian's GCC cross-compiler packaging and build rules.
- `sources/gcc-14_14.2.0.orig.tar.gz` plus `gcc-14_14.2.0-19.debian.tar.xz`: complete GCC source and exact Debian modifications used by the two GCC runtime DLLs.
- `sources/mingw-w64_12.0.0.orig.tar.bz2` plus `mingw-w64_12.0.0-5.debian.tar.xz`: exact MinGW CRT source and Debian modifications used in that GCC build.
- The matching `.dsc` files contain original checksums and build-dependency declarations; detached signatures are preserved where provided. Their signatures were not independently checked against a separately trusted keyring during this packaging audit.
- `sources/tesseract-db0ec62f81b0737fbbe184d8fea40af5738f8eef.tar.gz`: the complete source tree of the official Tesseract 5.5.3 release tag, including its build scripts.
- `sources/tessdata-fast-LICENSE`: the license from the same fixed tessdata_fast commit as the separately supplied `eng` and `est` model files.
- `sources/GPL-3.0.txt`: the GPLv3 text. Applicable LGPL texts, GCC Runtime Library Exception, and original component copyright notices are retained in `notices/` and the complete source archives.

`notices/binary/` preserves notice paths from exact binary packages. `notices/source/` adds notices recovered from exact sources, including giflib and LZ4 notices absent from their binary packages and JBIG source headers that identify the “or later” grant.

## Rebuilding covered components

The source packages are complete source deliveries; an upstream home-page link is not the source fulfillment mechanism. Keep these archives with the binary package when redistributing it.

For an MSYS2 library, unpack its `.src.tar.zst` in a development environment with the MinGW64 toolchain, inspect `.SRCINFO` for the exact upstream source/checksums and `PKGBUILD` for dependencies, then use that recipe's `prepare`, `build`, and `package` instructions through MSYS2's `makepkg-mingw`. The local patch files are the changes used by the distributor. This archive preserves them rather than silently substituting current upstream versions.

Winpthreads uses an embedded bare Git repository. Its pinned commit is `d999af62247693a8b5b25a98d67316c8bb2dcd37`. An offline export with `git -c core.abbrev=no -c core.autocrlf=false --git-dir=<unpacked-repository> archive --format=tar <commit>` has SHA-256 `32732d20d8bbcd3626365f5a2ca7368428fec4ce1fc2fd4e308c0e82a7108088`. Follow the included `PKGBUILD` to apply its patch and build the MinGW64 variant.

For the GCC libraries, reconstruct each Debian source tree from its `.dsc` and sibling source files using `dpkg-source -x`. The GCC MinGW `debian/control` and `debian/rules` describe the cross-build; the exact binary build used `gcc-14-source 14.2.0-19` and `mingw-w64-common` / `mingw-w64-x86-64-dev 12.0.0-5`. Build in an isolated Debian environment with those source versions and the declared build dependencies. The source and exception notices apply to the covered GCC runtime files; retain the MinGW CRT copyright terms too.

For Tesseract, follow its included build documentation and `nsis/` recipe, with the pinned dependency source versions. There is a known difference between the tag's installer recipe and the actual published binaries: the script names Ubuntu/win32 GCC libraries, while the two shipped GCC DLLs byte-match Debian GCC 14 POSIX. Source provenance is documented, but a bit-for-bit clean-room recreation of the complete installer has not been demonstrated. Do not describe these materials as evidence that such a rebuild has passed.

Recipients retain the modification, rebuilding, and other rights granted by the included component licenses. Published binary hash checks identify the packaged build; they do not replace those rights or this source delivery. Applicable license notices and source materials must accompany redistribution of the covered components.
