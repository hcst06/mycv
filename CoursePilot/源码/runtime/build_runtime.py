"""Build CoursePilot's redistributable Python runtimes on Windows. Uses only the standard library."""

import argparse
import concurrent.futures
import hashlib
import json
import os
from pathlib import Path, PurePosixPath
import shutil
import subprocess
import tempfile
import urllib.request
import zipfile


HERE = Path(__file__).resolve().parent
LOCK_PATH = HERE / "wheels.lock.json"
LOCK = json.loads(LOCK_PATH.read_text(encoding="utf-8"))
CACHE = Path(tempfile.gettempdir()) / "CoursePilot-runtime-downloads"
BUILD_ID = hashlib.sha256(LOCK_PATH.read_bytes() + Path(__file__).read_bytes()).hexdigest()

# The official isolated path file omits both a script's directory and its working directory.
# Keep the isolation from the machine Python, then restore local project imports explicitly.
PROJECT_IMPORTS = """import os
import sys

project = os.getcwd()
entry = sys.argv[0] if sys.argv else ''
folder = os.path.dirname(os.path.abspath(entry)) if entry and not entry.startswith('-') else project
sys.path.insert(0, folder)
if os.path.normcase(project) != os.path.normcase(folder):
    sys.path.insert(1, project)
"""


def fetch(item):
    name, spec = item
    cached = CACHE / name
    expected = spec["sha256"]
    if cached.is_file() and hashlib.sha256(cached.read_bytes()).hexdigest() == expected:
        return
    with tempfile.NamedTemporaryFile(dir=CACHE, delete=False) as tmp:
        partial = Path(tmp.name)
    try:
        with urllib.request.urlopen(spec["url"], timeout=90) as response, partial.open("wb") as out:
            shutil.copyfileobj(response, out)
        if hashlib.sha256(partial.read_bytes()).hexdigest() != expected:
            raise ValueError("SHA-256 mismatch for " + name)
        os.replace(str(partial), str(cached))
    finally:
        if partial.exists():
            partial.unlink()


def unpack(archive_path, destination, wheel=False):
    with zipfile.ZipFile(archive_path) as archive:
        for member in archive.infolist():
            path = PurePosixPath(member.filename)
            if path.is_absolute() or ".." in path.parts or ":" in member.filename or "\\" in member.filename:
                raise ValueError("Invalid member in " + archive_path.name)
            if member.is_dir():
                continue
            base = destination
            if wheel and path.parts[0].endswith(".data"):
                if path.parts[1] == "headers":
                    base = destination.parent.parent / "Include" / archive_path.name.split("-", 1)[0]
                elif path.parts[1] not in ("purelib", "platlib"):
                    raise ValueError("Unexpected wheel install scheme: " + member.filename)
                path = PurePosixPath(*path.parts[2:])
            target = base.joinpath(*path.parts)
            target.parent.mkdir(parents=True, exist_ok=True)
            with archive.open(member) as src, target.open("xb") as out:
                shutil.copyfileobj(src, out)


SMOKE = """from pathlib import Path
import sqlite3
import struct
import sys
import threading
import urllib.request
from importlib import metadata

from flask import Flask, render_template
from flask_sqlalchemy import SQLAlchemy
from sqlalchemy import text
from waitress import create_server
from helper import label
from course_settings import answer

assert sys.flags.isolated and sys.flags.utf8_mode
assert struct.calcsize("P") * 8 == int(sys.argv[1])
assert ".".join(map(str, sys.version_info[:3])) == sys.argv[2]
assert not any("CoursePilot-FakePython" in path for path in sys.path)
assert sqlite3.connect(":memory:").execute("select 2 + 3").fetchone()[0] == 5
app = Flask(__name__, template_folder=str(Path.cwd() / "templates"))
app.config["SQLALCHEMY_DATABASE_URI"] = "sqlite:///:memory:"
db = SQLAlchemy(app)

@app.route("/hello")
def hello():
    value = db.session.execute(text("select 42")).scalar_one()
    return render_template("hello.html", title=label, result=value + answer)

server = create_server(app, host="127.0.0.1", port=0)
threading.Thread(target=server.run, daemon=True).start()
opener = urllib.request.build_opener(urllib.request.ProxyHandler({}))
with opener.open("http://127.0.0.1:%d/hello" % int(server.effective_port), timeout=10) as res:
    assert res.status == 200 and res.read().decode("utf-8") == "网络课程 47"
server.task_dispatcher.shutdown()
server.close()
print("PASS Python %s %s-bit | Flask %s | Flask-SQLAlchemy %s | Waitress %s | SQLite %s" %
      (sys.argv[2], sys.argv[1], metadata.version("flask"), metadata.version("flask-sqlalchemy"),
       metadata.version("waitress"), sqlite3.sqlite_version))
"""


def smoke(executable, platform):
    with tempfile.TemporaryDirectory(prefix="coursepilot-sample-") as temp:
        project = Path(temp)
        scripts = project / "课堂脚本"
        scripts.mkdir()
        (project / "templates").mkdir()
        (project / "templates" / "hello.html").write_text("{{ title }} {{ result }}", encoding="utf-8")
        (project / "course_settings.py").write_text("answer = 5\n", encoding="utf-8")
        (scripts / "helper.py").write_text("label = '网络课程'\n", encoding="utf-8")
        entry = scripts / "app.py"
        entry.write_text(SMOKE, encoding="utf-8")
        env = dict(os.environ, PYTHONHOME=str(project / "CoursePilot-FakePython"),
                   PYTHONPATH=str(project / "CoursePilot-FakePython"), PYTHONIOENCODING="ascii")
        bits = "32" if platform["arch"] == "win32" else "64"
        subprocess.run([str(executable), "-B", "-E", "-s", "-X", "utf8", "-u",
                        str(entry), bits, platform["version"]], cwd=project, env=env, check=True, timeout=30)


def build(output):
    CACHE.mkdir(exist_ok=True)
    output.mkdir(parents=True, exist_ok=True)
    pending = {}
    for label, platform in LOCK["platforms"].items():
        existing = output / label
        if existing.exists():
            marker = existing / "coursepilot-runtime.json"
            if not marker.is_file() or json.loads(marker.read_text(encoding="utf-8")).get("build") != BUILD_ID:
                raise SystemExit("Choose a fresh --output directory; unrelated or older runtime at " + str(existing))
            smoke(existing / "python.exe", platform)
        else:
            pending[label] = platform
    if not pending:
        return

    downloads = {}
    for platform in pending.values():
        downloads[platform["url"].rsplit("/", 1)[1]] = platform
        for name in platform["wheels"]:
            downloads[name] = LOCK["wheels"][name]
    with concurrent.futures.ThreadPoolExecutor(max_workers=6) as pool:
        list(pool.map(fetch, downloads.items()))

    with tempfile.TemporaryDirectory(dir=output, prefix=".assembling-") as temp:
        stage = Path(temp)
        for label, platform in pending.items():
            target = stage / label
            archive = CACHE / platform["url"].rsplit("/", 1)[1]
            # Python.org publishes MD5 for these release files. SHA-256 is also pinned in the lock.
            if hashlib.md5(archive.read_bytes()).hexdigest() != platform["md5"]:
                raise ValueError("Python release checksum mismatch: " + archive.name)
            unpack(archive, target)
            site = target / "Lib" / "site-packages"
            for name in platform["wheels"]:
                unpack(CACHE / name, site, wheel=True)
            stdlib = "python" + "".join(platform["version"].split(".")[:2])
            (target / (stdlib + "._pth")).write_text(
                stdlib + ".zip\n.\nLib/site-packages\nimport site\n", encoding="ascii")
            (target / "sitecustomize.py").write_text(PROJECT_IMPORTS, encoding="ascii")
            marker = dict(build=BUILD_ID, python=platform["version"], architecture=platform["arch"], wheels=platform["wheels"])
            (target / "coursepilot-runtime.json").write_text(json.dumps(marker, indent=2) + "\n", encoding="utf-8")
            smoke(target / "python.exe", platform)
        for label in pending:
            (stage / label).rename(output / label)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", type=Path, default=HERE.parent / "dist" / "runtime")
    args = parser.parse_args()
    if os.name != "nt":
        parser.error("Build on 64-bit Windows so both bundled interpreters can be tested.")
    build(args.output.resolve())
