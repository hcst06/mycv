"""Package an already tested CoursePilot build; uses only Python's standard library.

This does not execute Windows tests. The caller supplies their successful result,
then this script verifies the source revision, runtime provenance and ZIP bytes.
"""

import argparse
import hashlib
import json
import os
from pathlib import Path, PurePosixPath
import re
import shutil
import subprocess
import tempfile
import zipfile


EXE_NAME = "研码课程助手.exe"
SOURCE_NAME = "源码"
IGNORED_SOURCE_ROOTS = {"dist", "bin", "obj"}


def sha256(path):
    digest = hashlib.sha256()
    with path.open("rb") as stream:
        for chunk in iter(lambda: stream.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest()


def git(directory, *arguments):
    return subprocess.check_output(["git", "-C", str(directory), *arguments])


def safe_name(name):
    """Require an unambiguous, relative Windows ZIP member name."""
    path = PurePosixPath(name)
    if (not name or path.is_absolute() or "\\" in name or ":" in name
            or str(path) != name or any(ord(c) < 32 for c in name)):
        raise ValueError("Unsafe package path: " + repr(name))
    for part in path.parts:
        if part in {".", ".."} or part.endswith((".", " ")):
            raise ValueError("Unsafe package path: " + repr(name))
        if re.fullmatch(r"(?i)(con|prn|aux|nul|com[1-9]|lpt[1-9])(?:\..*)?", part):
            raise ValueError("Reserved Windows package path: " + repr(name))
    return path


def regular_file(path, root):
    relative = path.relative_to(root)
    current = root
    for part in relative.parts:
        current = current / part
        if current.is_symlink():
            raise ValueError("Symlinks are not allowed in a package: " + str(current))
    if not path.is_file():
        raise ValueError("Required package file is missing: " + str(path))
    path.resolve().relative_to(root.resolve())
    return path


def tracked_sources(source_root):
    repo = Path(git(source_root, "rev-parse", "--show-toplevel").decode("utf-8").strip())
    prefix = (source_root / SOURCE_NAME).relative_to(repo).as_posix()
    records = git(repo, "ls-files", "--stage", "-z", "--", prefix).split(b"\0")
    result = {}
    for record in records:
        if not record:
            continue
        header, encoded_name = record.split(b"\t", 1)
        mode, _blob, stage = header.decode("ascii").split()
        relative = PurePosixPath(encoded_name.decode("utf-8")).relative_to(prefix)
        if (relative.parts[0] in IGNORED_SOURCE_ROOTS or "__pycache__" in relative.parts
                or relative.suffix in {".pyc", ".pyo"}):
            continue
        if mode not in {"100644", "100755"} or stage != "0":
            raise ValueError("Unsupported source entry: " + str(relative))
        name = str(PurePosixPath(SOURCE_NAME) / relative)
        result[name] = regular_file(source_root.joinpath(*PurePosixPath(name).parts), source_root)
    for required in ("build.ps1", "tests/run.ps1", "runtime/build_runtime.py", "runtime/wheels.lock.json"):
        if SOURCE_NAME + "/" + required not in result:
            raise ValueError("Required tracked source file is missing: " + required)
    return repo, result


def runtime_files(source_root, dist):
    source_runtime = source_root / SOURCE_NAME / "runtime"
    lock_path = source_runtime / "wheels.lock.json"
    builder = source_runtime / "build_runtime.py"
    lock_bytes = regular_file(lock_path, source_root).read_bytes()
    lock = json.loads(lock_bytes.decode("utf-8-sig"))
    build_id = hashlib.sha256(lock_bytes + regular_file(builder, source_root).read_bytes()).hexdigest()
    if set(lock["platforms"]) != {"modern", "legacy"}:
        raise ValueError("The runtime lock must define modern and legacy interpreters.")
    runtime_root = dist / "runtime"
    result = {}
    for edition in ("modern", "legacy"):
        folder = runtime_root / edition
        regular_file(folder / "python.exe", dist)
        marker = json.loads(regular_file(folder / "coursepilot-runtime.json", dist).read_text(encoding="utf-8-sig"))
        platform = lock["platforms"][edition]
        expected = {"build": build_id, "python": platform["version"],
                    "architecture": platform["arch"], "wheels": platform["wheels"]}
        if any(marker.get(key) != value for key, value in expected.items()):
            raise ValueError("Runtime marker does not match the checked-out source: " + edition)
        for path in folder.rglob("*"):
            if path.is_symlink():
                raise ValueError("Runtime symlink is not allowed: " + str(path))
            if path.is_file():
                name = path.relative_to(dist).as_posix()
                result[name] = regular_file(path, dist)
    return result, build_id


def json_bytes(value):
    return (json.dumps(value, ensure_ascii=False, indent=2, sort_keys=True) + "\n").encode("utf-8")


def write_zip(path, members):
    with zipfile.ZipFile(path, "x", compression=zipfile.ZIP_DEFLATED, compresslevel=9) as archive:
        for name, payload in sorted(members.items()):
            info = zipfile.ZipInfo(name, (1980, 1, 1, 0, 0, 0))
            info.compress_type = zipfile.ZIP_DEFLATED
            info.create_system = 0
            info.external_attr = 0x20
            with archive.open(info, "w") as target:
                if isinstance(payload, bytes):
                    target.write(payload)
                else:
                    with payload.open("rb") as source:
                        shutil.copyfileobj(source, target)


def verify_zip(path, expected):
    """CRC, exact member inventory and extracted-file SHA-256 verification."""
    with zipfile.ZipFile(path) as archive:
        names = archive.namelist()
        if len(names) != len(set(names)) or set(names) != set(expected):
            raise ValueError("ZIP member inventory mismatch.")
        for name in names:
            safe_name(name)
        corrupt = archive.testzip()
        if corrupt is not None:
            raise ValueError("ZIP CRC failure: " + corrupt)
        with tempfile.TemporaryDirectory(prefix="CoursePilot-package-verify-") as temp:
            archive.extractall(temp)
            for name, digest in expected.items():
                if sha256(Path(temp).joinpath(*PurePosixPath(name).parts)) != digest:
                    raise ValueError("ZIP round-trip SHA-256 mismatch: " + name)


def package(source_root, dist, output, label, metadata_path):
    if not re.fullmatch(r"[A-Za-z0-9][A-Za-z0-9._-]{0,47}", label):
        raise ValueError("Label must be 1-48 ASCII letters, digits, dots, underscores or hyphens.")
    source_root, dist, output = (Path(path).absolute() for path in (source_root, dist, output))
    if source_root.is_symlink() or dist.is_symlink() or output.is_symlink():
        raise ValueError("Source, dist and output must not be symlinks.")
    metadata = json.loads(Path(metadata_path).read_text(encoding="utf-8-sig"))
    if metadata.get("cloud_tests", {}).get("status") != "passed":
        raise ValueError("Successful cloud test metadata is required before packaging.")
    if metadata.get("windows7_acceptance") != "pending":
        raise ValueError("Cloud packaging must leave Windows 7 acceptance pending.")
    source_sha = metadata.get("source_sha", "")
    if not re.fullmatch(r"[a-f0-9]{40}", source_sha):
        raise ValueError("A full source commit SHA is required.")
    run_id, attempt = str(metadata.get("run_id", "")), str(metadata.get("run_attempt", ""))
    if not re.fullmatch(r"[1-9][0-9]*", run_id) or not re.fullmatch(r"[1-9][0-9]*", attempt):
        raise ValueError("Positive run_id and run_attempt values are required.")
    repo, members = tracked_sources(source_root)
    if git(repo, "rev-parse", "HEAD").decode("ascii").strip() != source_sha:
        raise ValueError("Source checkout HEAD differs from build metadata.")
    git(repo, "diff", "--exit-code", "--quiet", "HEAD", "--",
        str(source_root / SOURCE_NAME), str(source_root / "AGENTS.md"), str(source_root / "使用说明.txt"))
    source_count = len(members)
    members[EXE_NAME] = regular_file(dist / EXE_NAME, dist)
    members["使用说明.txt"] = regular_file(source_root / "使用说明.txt", source_root)
    members["AGENTS.md"] = regular_file(source_root / "AGENTS.md", source_root)
    runtimes, build_id = runtime_files(source_root, dist)
    members.update(runtimes)
    basename = "CoursePilot-Windows-{}-{}-{}-{}".format(label, source_sha[:12], run_id, attempt)
    zip_name = basename + ".zip"
    metadata["package"] = {"label": label, "zip_name": zip_name,
                           "exe_sha256": sha256(members[EXE_NAME]),
                           "runtime_build_id": build_id, "source_file_count": source_count}
    members["BUILD-INFO.json"] = json_bytes(metadata)
    normalized = set()
    for name in members:
        safe_name(name)
        if name.casefold() in normalized:
            raise ValueError("Case-insensitive ZIP path collision: " + name)
        normalized.add(name.casefold())
    checksums = {name: hashlib.sha256(value).hexdigest() if isinstance(value, bytes) else sha256(value)
                 for name, value in members.items()}
    members["SHA256SUMS.txt"] = "".join(digest + "  " + name + "\n" for name, digest in sorted(checksums.items())).encode("utf-8")
    checksums["SHA256SUMS.txt"] = hashlib.sha256(members["SHA256SUMS.txt"]).hexdigest()

    output.mkdir(parents=True, exist_ok=True)
    outputs = {"zip_path": output / zip_name, "checksum_path": output / (zip_name + ".sha256"),
               "manifest_path": output / (basename + ".BUILD-INFO.json")}
    if any(path.exists() for path in outputs.values()):
        raise FileExistsError("Package outputs already exist; use a new run attempt or directory.")
    with tempfile.TemporaryDirectory(prefix=".packaging-", dir=output) as temp:
        staged_zip = Path(temp) / zip_name
        write_zip(staged_zip, members)
        verify_zip(staged_zip, checksums)
        zip_digest = sha256(staged_zip)
        staged_checksum = Path(temp) / outputs["checksum_path"].name
        staged_checksum.write_text(zip_digest + "  " + zip_name + "\n", encoding="ascii")
        external_metadata = dict(metadata, zip_sha256=zip_digest,
                                 package_validation={"zip_crc": "passed", "file_sha256_roundtrip": "passed"})
        staged_manifest = Path(temp) / outputs["manifest_path"].name
        staged_manifest.write_bytes(json_bytes(external_metadata))
        for key, destination in outputs.items():
            # Exclusive creation also prevents accidental replacement during a concurrent run.
            with (Path(temp) / destination.name).open("rb") as src, destination.open("xb") as dst:
                shutil.copyfileobj(src, dst)
    if sha256(outputs["zip_path"]) != zip_digest:
        raise ValueError("Final ZIP SHA-256 differs from the verified staged archive.")
    result = {key: str(path) for key, path in outputs.items()}
    result.update(zip_name=zip_name, zip_sha256=zip_digest)
    return result


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("source-root", "dist", "output", "metadata"):
        parser.add_argument("--" + name, required=True, type=Path)
    parser.add_argument("--label", default="1.6-ci")
    args = parser.parse_args()
    result = package(args.source_root, args.dist, args.output, args.label, args.metadata)
    print(json.dumps(result, ensure_ascii=False, indent=2))
    if os.environ.get("GITHUB_OUTPUT"):
        with open(os.environ["GITHUB_OUTPUT"], "a", encoding="utf-8") as output:
            for key, value in result.items():
                if "\n" in value or "\r" in value:
                    raise ValueError("Invalid multiline output value.")
                output.write(key + "=" + value + "\n")


if __name__ == "__main__":
    main()
