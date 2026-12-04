"""Packaging tests use fake binaries; they do not certify Windows execution."""

import hashlib
import importlib.util
import json
from pathlib import Path
import subprocess
import tempfile
import unittest
import zipfile


SPEC = importlib.util.spec_from_file_location("coursepilot_package", Path(__file__).with_name("package.py"))
PACKAGE = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(PACKAGE)


class PackagingTests(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory(prefix="CoursePilot-package-test-")
        self.addCleanup(self.temporary.cleanup)
        self.root = Path(self.temporary.name)
        self.repo = self.root / "repository"
        self.repo.mkdir()
        self.course = self.repo / "CoursePilot"
        self.source = self.course / "源码"
        self.dist = self.source / "dist"
        self.output = self.root / "artifacts"
        self.metadata_file = self.root / "build-info.json"
        self.git("init", "--quiet")
        self.git("config", "core.autocrlf", "false")
        self.lock = {"platforms": {
            "modern": {"version": "3.12.10", "arch": "amd64", "wheels": []},
            "legacy": {"version": "3.8.10", "arch": "win32", "wheels": []}}, "wheels": {}}
        fixtures = {
            "AGENTS.md": "Test instructions\n",
            "使用说明.txt": "测试说明\n",
            "源码/build.ps1": "# fixture build\n",
            "源码/tests/run.ps1": "# fixture regression launcher\n",
            "源码/runtime/build_runtime.py": "# fixture runtime builder\n",
            "源码/runtime/wheels.lock.json": json.dumps(self.lock),
            "源码/src/Program.cs": "// fixture source\n",
        }
        for name, content in fixtures.items():
            path = self.course / name
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_text(content, encoding="utf-8")
        self.commit()
        self.metadata = {
            "source_sha": self.git("rev-parse", "HEAD").strip(), "workflow_sha": "f" * 40,
            "repository": "fixture/coursepilot", "source_ref": "fixture",
            "run_id": "12345", "run_attempt": "1", "run_url": "https://example.invalid/fixture",
            "cloud_tests": {"status": "passed", "programs": 15, "python_test_executions": 4},
            "windows7_acceptance": "pending"}
        self.save_metadata()
        self.dist.mkdir()
        (self.dist / PACKAGE.EXE_NAME).write_bytes(b"MZ fake Windows executable, never executed")
        runtime_source = self.source / "runtime"
        build_id = hashlib.sha256((runtime_source / "wheels.lock.json").read_bytes()
                                  + (runtime_source / "build_runtime.py").read_bytes()).hexdigest()
        for edition, platform in self.lock["platforms"].items():
            folder = self.dist / "runtime" / edition
            folder.mkdir(parents=True)
            (folder / "python.exe").write_bytes(b"MZ fake Python executable, never executed")
            marker = {"build": build_id, "python": platform["version"],
                      "architecture": platform["arch"], "wheels": platform["wheels"]}
            (folder / "coursepilot-runtime.json").write_text(json.dumps(marker), encoding="utf-8")
            (folder / "LICENSE.txt").write_text("Fixture license", encoding="utf-8")

    def git(self, *arguments):
        return subprocess.check_output(["git", "-C", str(self.repo), *arguments], stderr=subprocess.PIPE).decode("utf-8")

    def commit(self):
        self.git("add", "CoursePilot")
        self.git("-c", "user.name=Packaging test", "-c", "user.email=packaging@example.invalid",
                 "commit", "--quiet", "-m", "Packaging test fixture")

    def save_metadata(self):
        self.metadata_file.write_text(json.dumps(self.metadata), encoding="utf-8")

    def build(self, label="1.6-ci"):
        return PACKAGE.package(self.course, self.dist, self.output, label, self.metadata_file)

    def test_layout_provenance_checksums_and_ignored_untracked_files(self):
        (self.source / "private.env").write_text("untracked fixture", encoding="utf-8")
        cache = self.source / "__pycache__"
        cache.mkdir()
        (cache / "temporary.pyc").write_bytes(b"ignored")
        result = self.build()
        self.assertEqual(result["zip_sha256"], PACKAGE.sha256(Path(result["zip_path"])))
        self.assertEqual(Path(result["checksum_path"]).read_text(encoding="ascii"),
                         result["zip_sha256"] + "  " + result["zip_name"] + "\n")
        with zipfile.ZipFile(result["zip_path"]) as archive:
            names = set(archive.namelist())
            self.assertTrue({PACKAGE.EXE_NAME, "使用说明.txt", "源码/build.ps1", "源码/tests/run.ps1",
                             "runtime/modern/python.exe", "runtime/legacy/python.exe",
                             "BUILD-INFO.json", "SHA256SUMS.txt", "AGENTS.md"} <= names)
            self.assertFalse(any("/dist/" in name or "__pycache__" in name or "private.env" in name for name in names))
            info = json.loads(archive.read("BUILD-INFO.json").decode("utf-8"))
            self.assertEqual(info["source_sha"], self.metadata["source_sha"])
            self.assertEqual(info["windows7_acceptance"], "pending")
            checksums = archive.read("SHA256SUMS.txt").decode("utf-8").splitlines()
            self.assertEqual(len(checksums), len(names) - 1)
            for line in checksums:
                digest, name = line.split("  ", 1)
                self.assertEqual(digest, hashlib.sha256(archive.read(name)).hexdigest())
        report = json.loads(Path(result["manifest_path"]).read_text(encoding="utf-8"))
        self.assertEqual(report["zip_sha256"], result["zip_sha256"])
        self.assertEqual(report["package_validation"]["file_sha256_roundtrip"], "passed")

    def test_existing_artifact_is_never_overwritten(self):
        result = self.build()
        original = Path(result["zip_path"]).read_bytes()
        with self.assertRaises(FileExistsError):
            self.build()
        self.assertEqual(original, Path(result["zip_path"]).read_bytes())

    def test_missing_bundled_runtime_is_an_error(self):
        (self.dist / "runtime" / "legacy" / "python.exe").unlink()
        with self.assertRaisesRegex(ValueError, "missing"):
            self.build()

    def test_mismatched_runtime_marker_is_an_error(self):
        marker = self.dist / "runtime" / "modern" / "coursepilot-runtime.json"
        data = json.loads(marker.read_text(encoding="utf-8"))
        data["build"] = "0" * 64
        marker.write_text(json.dumps(data), encoding="utf-8")
        with self.assertRaisesRegex(ValueError, "marker"):
            self.build()

    def test_unverified_cloud_tests_and_win7_claims_are_rejected(self):
        for changes in ({"cloud_tests": {"status": "not-run"}}, {"windows7_acceptance": "passed"}):
            with self.subTest(changes=changes):
                original = dict(self.metadata)
                self.metadata.update(changes)
                self.save_metadata()
                with self.assertRaises(ValueError):
                    self.build()
                self.metadata = original

    def test_metadata_must_match_actual_checkout(self):
        self.metadata["source_sha"] = "a" * 40
        self.save_metadata()
        with self.assertRaisesRegex(ValueError, "HEAD"):
            self.build()

    def test_local_source_edits_are_rejected(self):
        (self.source / "src" / "Program.cs").write_text("// modified source", encoding="utf-8")
        with self.assertRaises(subprocess.CalledProcessError):
            self.build()

    def test_runtime_symlink_is_rejected(self):
        target = self.dist / "runtime" / "modern" / "escaped.txt"
        try:
            target.symlink_to(self.metadata_file)
        except OSError as error:
            self.skipTest("Symlink creation is unavailable: " + str(error))
        with self.assertRaisesRegex(ValueError, "symlink"):
            self.build()

    def test_invalid_label_cannot_escape_output_directory(self):
        for label in ("../release", "bad\nname", "标签", "a" * 49):
            with self.subTest(label=label), self.assertRaises(ValueError):
                self.build(label)

    def test_zip_roundtrip_rejects_unsafe_member_and_bad_checksum(self):
        for name, digest in (("../escape.txt", hashlib.sha256(b"fixture").hexdigest()),
                             ("safe.txt", "0" * 64)):
            with self.subTest(name=name):
                path = self.root / "bad.zip"
                with zipfile.ZipFile(path, "w") as archive:
                    archive.writestr(name, b"fixture")
                with self.assertRaises(ValueError):
                    PACKAGE.verify_zip(path, {name: digest})


if __name__ == "__main__":
    unittest.main()
