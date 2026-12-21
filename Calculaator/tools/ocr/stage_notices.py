"""Stage short-path readable grants and a deterministic full-path notice archive."""
import argparse
import hashlib
import json
from pathlib import Path
import zipfile


def digest(data):
    return hashlib.sha256(data).hexdigest()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--runtime-root", required=True, type=Path)
    args = parser.parse_args()
    root = args.runtime_root.resolve()
    lock = json.loads(Path(__file__).with_name("ocr-runtime.lock.json").read_text(encoding="utf-8"))
    pinned = lock["distributionBundle"]
    source = root / "Sources" / pinned["file"]
    if source.stat().st_size != pinned["bytes"] or digest(source.read_bytes()) != pinned["sha256"]:
        raise ValueError("Source/notices bundle differs from lock")
    licenses = root / "licenses"
    licenses.mkdir(exist_ok=True)
    archive = licenses / "component-notices.zip"
    with zipfile.ZipFile(source) as original:
        paths = sorted(n for n in original.namelist() if n.startswith("notices/") and not n.endswith("/"))
        if len(paths) != pinned["notices"]:
            raise ValueError("Notice inventory differs from lock")
        notices = []
        with zipfile.ZipFile(archive, "w", compression=zipfile.ZIP_STORED) as output:
            for path in paths:
                body = original.read(path)
                info = zipfile.ZipInfo(path, date_time=(2026, 10, 20, 0, 0, 0))
                info.external_attr = 0o100644 << 16
                output.writestr(info, body)
                notices.append(dict(path=path, size=len(body), sha256=digest(body)))
        grants = [
            ("GPL-3.0.txt", "sources/GPL-3.0.txt", ["native OCR GPLv3 route", "libjbig-0.dll"]),
            ("LGPL-2.1.txt", "notices/binary/mingw-w64-x86_64-gettext-runtime-1.0-1-any.pkg.tar.zst/mingw64/share/licenses/gettext-runtime/intl/COPYING.LIB", ["libintl-8.dll", "libiconv-2.dll"]),
            ("LGPL-3.0.txt", "notices/source/mingw-w64-libidn2-2.3.8-4.src.tar.zst/libidn2-2.3.8.tar.gz/libidn2-2.3.8/COPYING.LESSERv3", ["libidn2-0.dll", "libunistring-5.dll"]),
            ("GCC-runtime-copyright.txt", "notices/source/gcc-14_14.2.0-19.debian.tar.xz/debian/copyright", ["libgcc_s_seh-1.dll", "libstdc++-6.dll", "GCC Runtime Library Exception"]),
            ("Apache-2.0.txt", "notices/source/tesseract-db0ec62f81b0737fbbe184d8fea40af5738f8eef.tar.gz/tesseract-db0ec62f81b0737fbbe184d8fea40af5738f8eef/LICENSE", ["tesseract.exe", "libtesseract-5.dll"]),
            ("tessdata-fast-LICENSE.txt", "sources/tessdata-fast-LICENSE", ["eng.traineddata", "est.traineddata"]),
        ]
        readable = []
        for filename, path, components in grants:
            body = original.read(path)
            (licenses / filename).write_bytes(body)
            readable.append(dict(path="licenses/" + filename, sourcePath=path, size=len(body),
                                 sha256=digest(body), components=components))
    index = dict(schema=1, archive="component-notices.zip", archiveSha256=digest(archive.read_bytes()),
                 sourceBundleSha256=pinned["sha256"], notices=notices, readableGrants=readable)
    (licenses / "NOTICE-INDEX.json").write_text(json.dumps(index, indent=2) + "\n", encoding="utf-8")
    print(f"Staged {len(notices)} full-path notice entries and {len(readable)} readable grants")


if __name__ == "__main__":
    main()
