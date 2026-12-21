"""Reconstruct pinned OCR sources/notices using public inputs; no payload execution.

Usage: python ocr-reconstruct-source-bundle.py --seven-zip ABSOLUTE_7Z_EXE
       --cache CACHE_DIRECTORY --output OUTPUT_ZIP
The reviewed manifest and user-facing source index default to this script's directory.
"""
import argparse
import hashlib
import io
import json
import lzma
import pathlib
import subprocess
import tarfile
import urllib.request
import zipfile
import zlib

def digest(data):
    return hashlib.sha256(data).hexdigest()

def read_tar(path, seven):
    if path.suffix == ".lz":
        payload = path.read_bytes()
        if payload[:5] != b"LZIP\x01":
            raise ValueError("Unsupported lzip header")
        ds = payload[5]
        dictionary = (1 << (ds & 31)) - ((1 << (ds & 31)) // 16) * (ds >> 5)
        dec = lzma.LZMADecompressor(format=lzma.FORMAT_RAW,
            filters=[dict(id=lzma.FILTER_LZMA1, dict_size=dictionary, lc=3, lp=0, pb=2)])
        data = dec.decompress(payload[6:])
        trailer = dec.unused_data
        if (len(trailer) != 20 or zlib.crc32(data) != int.from_bytes(trailer[:4], "little")
                or len(data) != int.from_bytes(trailer[4:12], "little")
                or len(payload) != int.from_bytes(trailer[12:], "little")):
            raise ValueError("Invalid lzip trailer")
    else:
        data = subprocess.run([str(seven), "x", "-so", str(path)],
                              capture_output=True, check=True).stdout
    return tarfile.open(fileobj=io.BytesIO(data), mode="r:")

def check_relative(name):
    p = pathlib.PurePosixPath(name)
    if p.is_absolute() or ".." in p.parts or "\\" in name or ":" in name:
        raise ValueError("Unsafe archive/manifest path: " + name)
    return p.as_posix()

def obtain(row, cache):
    name = check_relative(row["path"])
    if pathlib.PurePosixPath(name).name != name:
        raise ValueError("Input path must be a basename")
    path = cache / name
    if not path.exists():
        with urllib.request.urlopen(row["url"], timeout=90) as response:
            body = response.read()
        if len(body) != row["size"] or digest(body) != row["sha256"]:
            raise ValueError("Downloaded input does not match lock: " + name)
        path.write_bytes(body)
    if path.stat().st_size != row["size"] or digest(path.read_bytes()) != row["sha256"]:
        raise ValueError("Cached input does not match lock: " + name)
    return path

def deb_tar(path, seven, scratch):
    data = path.read_bytes()
    if not data.startswith(b"!<arch>\n"):
        raise ValueError("Invalid deb archive")
    pos = 8
    while pos < len(data):
        head = data[pos:pos+60]
        name = head[:16].decode().strip().rstrip("/")
        size = int(head[48:58])
        body = data[pos+60:pos+60+size]
        pos += 60 + size + (size % 2)
        if name.startswith("data.tar"):
            output = scratch / (path.name + "-" + name)
            output.write_bytes(body)
            return read_tar(output, seven)
    raise ValueError("No data.tar in " + path.name)

def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--seven-zip", required=True, type=pathlib.Path)
    parser.add_argument("--cache", required=True, type=pathlib.Path)
    parser.add_argument("--output", required=True, type=pathlib.Path)
    parser.add_argument("--manifest", type=pathlib.Path, default=pathlib.Path(__file__).with_name("ocr-distribution-bundle-inputs.json"))
    parser.add_argument("--index", type=pathlib.Path, default=pathlib.Path(__file__).with_name("ocr-source-rebuild-index.md"))
    args = parser.parse_args()
    args.cache.mkdir(parents=True, exist_ok=True)
    scratch = args.cache / "portable-bundle-scratch"
    scratch.mkdir(exist_ok=True)
    lock = json.loads(args.manifest.read_text(encoding="utf-8"))
    manifest_bytes = (json.dumps(lock, indent=2) + "\n").encode("utf-8")
    if digest(args.seven_zip.read_bytes()) != lock["archiveReader"]["exeSha256"]:
        raise ValueError("7-Zip reader does not match reviewed payload")
    if digest(args.seven_zip.with_suffix(".dll").read_bytes()) != lock["archiveReader"]["dllSha256"]:
        raise ValueError("7-Zip DLL does not match reviewed payload")
    index_bytes = args.index.read_bytes().replace(b"\r\n", b"\n")
    if digest(index_bytes) != lock["sourceIndexSha256"]:
        raise ValueError("Source/rebuild index does not match reviewed manifest")
    entries = {
        "SOURCE-INDEX.md": index_bytes,
        "manifest.json": manifest_bytes,
    }
    source_paths = {}
    for row in lock["sourceInputs"]:
        path = obtain(row, args.cache)
        source_paths[row["path"]] = path
        entries["sources/" + row["path"]] = path
    notice_count = 0
    verified_native = set()
    for row in lock["binaryInputs"]:
        path = obtain(row, args.cache)
        tf = deb_tar(path, args.seven_zip, scratch) if path.suffix == ".deb" else read_tar(path, args.seven_zip)
        with tf:
            for m in tf:
                if not m.isfile():
                    continue
                # Verify every selected native file directly, not only its package archive.
                filename = pathlib.PurePosixPath(m.name).name
                selected = [dll for dll in lock["nativeDlls"]
                            if dll["binaryPackageUrl"] == row["url"] and dll["file"] == filename]
                if selected:
                    body = tf.extractfile(m).read()
                    if any(digest(body) != dll["sha256"] for dll in selected):
                        raise ValueError("Native DLL differs from reviewed manifest: " + filename)
                    verified_native.add(filename)
                is_notice = ("/share/licenses/" in "/" + m.name
                             or ("/share/doc/" in m.name and filename == "copyright"))
                if is_notice:
                    name = check_relative(m.name.lstrip("./"))
                    entries["notices/binary/" + row["path"] + "/" + name] = tf.extractfile(m).read()
                    notice_count += 1
    if verified_native != {dll["file"] for dll in lock["nativeDlls"]}:
        raise ValueError("One or more reviewed native DLLs were absent from their binary package")

    def collect(tf, prefix):
        nonlocal notice_count
        for m in tf:
            if not m.isfile() or m.size > 200_000:
                continue
            p = pathlib.PurePosixPath(m.name)
            is_notice = p.name.lower().startswith(("copying", "license", "licence", "notice", "copyright"))
            is_header = "/libjbig/" in m.name and p.suffix in (".c", ".h")
            if is_notice or is_header:
                name = check_relative(m.name.lstrip("./"))
                entries["notices/source/" + prefix + "/" + name] = tf.extractfile(m).read()
                notice_count += 1

    for name, path in source_paths.items():
        if ".tar." not in name or name.endswith((".asc", ".sig")):
            continue
        with read_tar(path, args.seven_zip) as tf:
            collect(tf, name)
            # MSYS2 source archives contain upstream archives. GCC's full source
            # stays intact; its exact Debian copyright is in the patch archive.
            if not name.startswith("mingw-w64-") or not name.endswith(".src.tar.zst"):
                continue
            for m in tf:
                if not m.isfile() or ".tar." not in m.name or m.name.endswith((".asc", ".sig")):
                    continue
                nested_name = pathlib.PurePosixPath(m.name).name
                nested = scratch / (name + "-" + nested_name)
                nested.write_bytes(tf.extractfile(m).read())
                with read_tar(nested, args.seven_zip) as inner:
                    collect(inner, name + "/" + nested_name)
    for name in entries:
        check_relative(name)
    content = []
    for name, item in sorted(entries.items()):
        body = item.read_bytes() if isinstance(item, pathlib.Path) else item
        content.append(dict(path=name, size=len(body), sha256=digest(body)))
    entries["content-manifest.json"] = (json.dumps(content, indent=2) + "\n").encode()
    args.output.parent.mkdir(parents=True, exist_ok=True)
    with zipfile.ZipFile(args.output, "w", compression=zipfile.ZIP_STORED) as z:
        for name, item in sorted(entries.items()):
            body = item.read_bytes() if isinstance(item, pathlib.Path) else item
            info = zipfile.ZipInfo(name, date_time=(2026, 10, 20, 0, 0, 0))
            info.external_attr = 0o100644 << 16
            z.writestr(info, body)
    with zipfile.ZipFile(args.output) as z:
        if z.testzip() is not None:
            raise ValueError("ZIP integrity failure")
        for row in content:
            if digest(z.read(row["path"])) != row["sha256"]:
                raise ValueError("ZIP member digest mismatch")
    summary = dict(file=args.output.name, sha256=digest(args.output.read_bytes()),
                   size=args.output.stat().st_size, files=len(entries), nativeDllCount=len(lock["nativeDlls"]),
                   sourceInputCount=len(lock["sourceInputs"]), noticeCount=notice_count)
    args.output.with_suffix(".summary.json").write_text(json.dumps(summary, indent=2) + "\n")
    print(json.dumps(summary, indent=2))

if __name__ == "__main__":
    main()
