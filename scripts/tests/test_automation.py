#!/usr/bin/env python3
"""Tests for the spec-watch, spec-bump-merge and dart-auto-release scripts."""
import contextlib
import importlib.util
import io
import json
import os
import subprocess
import sys
import tempfile
import threading
import unittest
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from urllib.parse import urlsplit

SCRIPTS = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(SCRIPTS))


def load_script(name, filename):
    spec = importlib.util.spec_from_file_location(name, SCRIPTS / filename)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def run(cmd, cwd=None, check=True, env=None):
    proc = subprocess.run(cmd, cwd=cwd, env=env, text=True, capture_output=True)
    if check and proc.returncode != 0:
        raise AssertionError(f"command failed: {cmd}\n{proc.stdout}\n{proc.stderr}")
    return proc


def git(path, *args, check=True, env=None):
    proc = run(["git", "-C", str(path), *args], check=check, env=env)
    return proc.stdout.strip()


def init_repo(path, bare=False):
    path = Path(path)
    path.mkdir(parents=True, exist_ok=True)
    if bare:
        run(["git", "init", "--bare", "-q", str(path)])
        git(path, "symbolic-ref", "HEAD", "refs/heads/main")
        return path
    run(["git", "init", "-q", str(path)])
    git(path, "symbolic-ref", "HEAD", "refs/heads/main")
    git(path, "config", "user.name", "Test User")
    git(path, "config", "user.email", "test@example.com")
    return path


def commit_all(repo, message):
    git(repo, "add", "-A")
    git(repo, "commit", "-q", "-m", message)
    return git(repo, "rev-parse", "HEAD")


class FakeGitHub:
    def __init__(self, handler):
        self.handler = handler
        self.requests = []
        outer = self

        class Handler(BaseHTTPRequestHandler):
            def log_message(self, fmt, *args):
                pass

            def _handle(self):
                length = int(self.headers.get("Content-Length") or 0)
                raw = self.rfile.read(length) if length else b""
                body = json.loads(raw.decode("utf-8")) if raw else None
                outer.requests.append({
                    "method": self.command,
                    "path": self.path,
                    "route": urlsplit(self.path).path,
                    "query": urlsplit(self.path).query,
                    "body": body,
                    "auth": self.headers.get("Authorization"),
                })
                status, payload = outer.handler(self.command, urlsplit(self.path).path, body, self.path)
                data = b"" if payload is None else json.dumps(payload).encode("utf-8")
                self.send_response(status)
                self.send_header("Content-Type", "application/json")
                self.send_header("Content-Length", str(len(data)))
                self.end_headers()
                self.wfile.write(data)

            do_GET = _handle
            do_POST = _handle
            do_PATCH = _handle
            do_PUT = _handle

        self.httpd = ThreadingHTTPServer(("127.0.0.1", 0), Handler)
        self.thread = threading.Thread(target=self.httpd.serve_forever, daemon=True)

    @property
    def url(self):
        return f"http://127.0.0.1:{self.httpd.server_address[1]}"

    def __enter__(self):
        self.thread.start()
        return self

    def __exit__(self, *exc):
        self.httpd.shutdown()
        self.httpd.server_close()
        self.thread.join(timeout=5)


def write_executable(path, text):
    path.write_text(text, encoding="utf-8")
    path.chmod(0o755)


class SpecWatchTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory(prefix="spec-watch-test-")
        self.root = Path(self.tmp.name)
        self.remote = init_repo(self.root / "ax25spec.git", bare=True)
        seed = self.root / "seed"
        run(["git", "clone", "-q", str(self.remote), str(seed)])
        git(seed, "symbolic-ref", "HEAD", "refs/heads/main")
        git(seed, "config", "user.name", "Test User")
        git(seed, "config", "user.email", "test@example.com")
        (seed / "spec-sdl").mkdir()
        (seed / "spec-sdl" / "page.txt").write_text("one\n", encoding="utf-8")
        commit_all(seed, "first ax25spec commit")
        (seed / "spec-sdl" / "page.txt").write_text("two\n", encoding="utf-8")
        self.pin = commit_all(seed, "pin commit")
        (seed / "spec-sdl" / "page.txt").write_text("three\n", encoding="utf-8")
        self.upstream = commit_all(seed, "Update README with new link")
        git(seed, "push", "-q", "origin", "main")

        self.repo = init_repo(self.root / "repo")
        run(["git", "-C", str(self.repo), "-c", "protocol.file.allow=always",
             "submodule", "add", "-q", str(self.remote), "ax25spec"])
        git(self.repo / "ax25spec", "checkout", "-q", "--detach", self.pin)
        (self.repo / "spec" / "dart" / "lib").mkdir(parents=True)
        (self.repo / "spec" / "dart" / "lib" / "gen.g.dart").write_text("old\n", encoding="utf-8")
        commit_all(self.repo, "initial superproject commit")

        self.fake_bin = self.root / "bin"
        self.fake_bin.mkdir()
        self.dotnet_marker = self.root / "dotnet-ran"
        write_executable(
            self.fake_bin / "dotnet",
            "#!/bin/sh\n"
            f"touch '{self.dotnet_marker}'\n"
            "printf 'new\\n' > spec/dart/lib/gen.g.dart\n",
        )

    def tearDown(self):
        self.tmp.cleanup()

    def script_env(self, base_url=None, **extra):
        env = os.environ.copy()
        env["PATH"] = str(self.fake_bin) + os.pathsep + env.get("PATH", "")
        for key in ("GH_TOKEN", "GITHUB_REPOSITORY", "GITHUB_API_URL", "APP_SLUG", "BOT_NAME", "BOT_EMAIL"):
            env.pop(key, None)
        if base_url:
            env["GITHUB_API_URL"] = base_url
        env.update(extra)
        return env

    def test_up_to_date_does_nothing(self):
        git(self.repo / "ax25spec", "checkout", "-q", "--detach", self.upstream)
        commit_all(self.repo, "pin upstream")
        proc = run([sys.executable, str(SCRIPTS / "spec-watch.py"),
                    "--repo", str(self.repo), "--dry-run"], env=self.script_env())
        self.assertIn("up to date", proc.stdout)
        self.assertFalse(self.dotnet_marker.exists())

    def test_ahead_dry_run_reports_commits_files_and_branch(self):
        proc = run([sys.executable, str(SCRIPTS / "spec-watch.py"),
                    "--repo", str(self.repo), "--dry-run"], env=self.script_env())
        self.assertIn(f"title: Advance ax25spec to {self.upstream}", proc.stdout)
        self.assertIn(f"would create branch spec-bump/{self.upstream[:7]}", proc.stdout)
        self.assertIn("Update README with new link", proc.stdout)
        self.assertIn("spec/dart/lib/gen.g.dart", proc.stdout)
        self.assertEqual(git(self.repo, "rev-parse", "HEAD"), git(self.repo, "rev-parse", "refs/heads/main"))
        self.assertEqual(git(self.repo, "branch", "--list", "spec-bump/*"), "")
        self.assertTrue(self.dotnet_marker.exists())

    def test_creates_branch_pushes_and_opens_pr(self):
        origin = init_repo(self.root / "super-origin.git", bare=True)
        git(self.repo, "remote", "add", "origin", str(origin))
        git(self.repo, "push", "-q", "-u", "origin", "main")

        created = []

        def handler(method, route, body, _raw):
            if method == "GET" and route == "/repos/o/r/pulls":
                return 200, []
            if method == "POST" and route == "/repos/o/r/pulls":
                created.append(body)
                return 201, {"number": 42, "html_url": "https://github.com/o/r/pull/42"}
            return 404, {"message": "not found"}

        with FakeGitHub(handler) as api:
            env = self.script_env(
                base_url=api.url,
                GH_TOKEN="test-token",
                GITHUB_REPOSITORY="o/r",
                BOT_NAME="release-bot[bot]",
                BOT_EMAIL="123+release-bot[bot]@users.noreply.github.com",
            )
            proc = run([sys.executable, str(SCRIPTS / "spec-watch.py"),
                        "--repo", str(self.repo)], env=env)
            self.assertEqual(len(created), 1)
            self.assertEqual(created[0]["title"], f"Advance ax25spec to {self.upstream}")
            self.assertEqual(created[0]["head"], f"spec-bump/{self.upstream[:7]}")
            self.assertEqual(created[0]["base"], "main")
            self.assertIn("Update README with new link", created[0]["body"])
            self.assertIn("spec/dart/lib/gen.g.dart", created[0]["body"])
            self.assertIn("opened PR: https://github.com/o/r/pull/42", proc.stdout)

            branch = f"spec-bump/{self.upstream[:7]}"
            remote_sha = git(origin, "rev-parse", f"refs/heads/{branch}")
            self.assertEqual(git(origin, "ls-tree", remote_sha, "ax25spec").split()[2], self.upstream)
            self.assertIn("new", git(origin, "show", f"{remote_sha}:spec/dart/lib/gen.g.dart"))
            author = git(origin, "show", "-s", "--format=%an <%ae>", remote_sha)
            self.assertEqual(author, "release-bot[bot] <123+release-bot[bot]@users.noreply.github.com>")
            patch = [r for r in api.requests if r["method"] in ("POST", "PATCH")]
            self.assertEqual(len(patch), 1)

    def test_updates_existing_spec_bump_pr(self):
        origin = init_repo(self.root / "super-origin.git", bare=True)
        git(self.repo, "remote", "add", "origin", str(origin))
        git(self.repo, "push", "-q", "-u", "origin", "main")
        old_sha = git(self.repo, "rev-parse", "main")
        old_tree = git(self.repo, "rev-parse", "main^{tree}")
        git(self.repo, "branch", "spec-bump/oldbranch", "main")
        git(self.repo, "push", "-q", "origin", "spec-bump/oldbranch")

        patches = []

        def handler(method, route, body, _raw):
            if method == "GET" and route == "/repos/o/r/pulls":
                return 200, [{
                    "number": 5,
                    "title": "Advance ax25spec to old",
                    "html_url": "https://github.com/o/r/pull/5",
                    "head": {"ref": "spec-bump/oldbranch", "sha": old_sha,
                             "repo": {"full_name": "o/r"}},
                }]
            if method == "GET" and route == f"/repos/o/r/git/commits/{old_sha}":
                return 200, {"tree": {"sha": old_tree}}
            if method == "PATCH" and route == "/repos/o/r/pulls/5":
                patches.append(body)
                return 200, {}
            return 404, {"message": "not found"}

        with FakeGitHub(handler) as api:
            env = self.script_env(
                base_url=api.url,
                GH_TOKEN="test-token",
                GITHUB_REPOSITORY="o/r",
                BOT_NAME="release-bot[bot]",
                BOT_EMAIL="123+release-bot[bot]@users.noreply.github.com",
            )
            proc = run([sys.executable, str(SCRIPTS / "spec-watch.py"),
                        "--repo", str(self.repo)], env=env)
            self.assertIn("updated PR #5", proc.stdout)
            self.assertEqual(len(patches), 1)
            self.assertEqual(patches[0]["title"], f"Advance ax25spec to {self.upstream}")
            new_sha = git(origin, "rev-parse", "refs/heads/spec-bump/oldbranch")
            self.assertNotEqual(new_sha, old_sha)
            self.assertEqual(git(origin, "ls-tree", new_sha, "ax25spec").split()[2], self.upstream)
            self.assertFalse([r for r in api.requests
                              if r["method"] == "POST" and r["route"] == "/repos/o/r/pulls"])


class SpecBumpMergeTests(unittest.TestCase):
    def setUp(self):
        self.module = load_script("spec_bump_merge_script", "spec-bump-merge.py")
        self.tmp = tempfile.TemporaryDirectory(prefix="merge-test-")
        self.root = Path(self.tmp.name)
        self.head_sha = "1" * 40
        self.spec_sha = "a" * 40
        self.event = {
            "workflow_run": {
                "id": 123,
                "name": "ci",
                "status": "completed",
                "conclusion": "success",
                "head_branch": "spec-bump/aaaaaaa",
                "head_sha": self.head_sha,
                "html_url": "https://github.com/o/r/actions/runs/123",
            },
            "repository": {"full_name": "o/r"},
        }
        self.event_file = self.root / "event.json"
        self.write_event()

    def tearDown(self):
        self.tmp.cleanup()

    def write_event(self):
        self.event_file.write_text(json.dumps(self.event), encoding="utf-8")

    def run_script(self, handler, *args):
        old_argv = sys.argv
        old_env = os.environ.copy()
        try:
            with FakeGitHub(handler) as api, contextlib.redirect_stdout(io.StringIO()) as out:
                os.environ["GITHUB_EVENT_PATH"] = str(self.event_file)
                os.environ["GITHUB_REPOSITORY"] = "o/r"
                os.environ["GITHUB_API_URL"] = api.url
                os.environ["GH_TOKEN"] = "test-token"
                sys.argv = ["spec-bump-merge.py", *args]
                rc = self.module.main()
            return rc, out.getvalue(), api.requests
        finally:
            sys.argv = old_argv
            os.environ.clear()
            os.environ.update(old_env)

    def base_pr(self):
        return {
            "number": 7,
            "title": f"Advance ax25spec to {self.spec_sha}",
            "html_url": "https://github.com/o/r/pull/7",
            "head": {"ref": "spec-bump/aaaaaaa", "sha": self.head_sha,
                     "repo": {"full_name": "o/r"}},
        }

    def test_green_run_with_matching_head_squash_merges(self):
        merges = []

        def handler(method, route, body, _raw):
            if method == "GET" and route == "/repos/o/r/pulls":
                return 200, [self.base_pr()]
            if method == "GET" and route == "/repos/o/r/actions/runs/123/jobs":
                return 200, [
                    {"name": "build", "conclusion": "success", "html_url": "u1"},
                    {"name": "main-only", "conclusion": "skipped", "html_url": "u2"},
                ]
            if method == "PUT" and route == "/repos/o/r/pulls/7/merge":
                merges.append(body)
                return 200, {"merged": True, "sha": "2" * 40}
            return 404, {"message": "not found"}

        rc, output, requests = self.run_script(handler)
        self.assertEqual(rc, 0)
        self.assertEqual(len(merges), 1)
        self.assertEqual(merges[0]["merge_method"], "squash")
        self.assertEqual(merges[0]["sha"], self.head_sha)
        self.assertIn("merged PR #7", output)
        self.assertFalse([r for r in requests if r["method"] in ("POST", "PATCH")])
        self.assertEqual(requests[0]["auth"], "Bearer test-token")

    def test_green_run_does_not_merge_when_pr_head_moved(self):
        merges = []

        def handler(method, route, body, _raw):
            if method == "GET" and route == "/repos/o/r/pulls":
                pr = self.base_pr()
                pr["head"]["sha"] = "9" * 40
                return 200, [pr]
            if method == "GET" and route == "/repos/o/r/actions/runs/123/jobs":
                return 200, [{"name": "build", "conclusion": "success"}]
            if method == "PUT":
                merges.append(body)
                return 200, {"merged": True}
            return 404, {"message": "not found"}

        rc, output, _ = self.run_script(handler)
        self.assertEqual(rc, 0)
        self.assertIn("differs from run head", output)
        self.assertEqual(merges, [])

    def test_failed_run_opens_issue_with_failing_jobs_and_run_link(self):
        self.event["workflow_run"]["conclusion"] = "failure"
        self.write_event()
        posts = []

        def handler(method, route, body, _raw):
            if method == "GET" and route == "/repos/o/r/pulls":
                return 200, [self.base_pr()]
            if method == "GET" and route == "/repos/o/r/actions/runs/123/jobs":
                return 200, [
                    {"name": "build", "conclusion": "success", "html_url": "u1"},
                    {"name": "codegen drift", "conclusion": "failure",
                     "html_url": "https://github.com/o/r/actions/runs/1230/job/2"},
                    {"name": "tests", "conclusion": "cancelled", "html_url": "u3"},
                ]
            if method == "GET" and route == "/repos/o/r/issues":
                return 200, []
            if method == "POST" and route == "/repos/o/r/issues":
                posts.append(body)
                return 201, {"number": 11, "html_url": "https://github.com/o/r/issues/11"}
            if method == "PUT":
                raise AssertionError("must not merge a failed run")
            return 404, {"message": "not found"}

        rc, output, _ = self.run_script(handler)
        self.assertEqual(rc, 0)
        self.assertEqual(len(posts), 1)
        self.assertEqual(posts[0]["title"], f"Spec bump {self.spec_sha} failing CI")
        self.assertIn("codegen drift (failure)", posts[0]["body"])
        self.assertIn("tests (cancelled)", posts[0]["body"])
        self.assertIn("Run: https://github.com/o/r/actions/runs/123", posts[0]["body"])
        self.assertNotIn("build (success)", posts[0]["body"])
        self.assertIn("opened issue #11", output)

    def test_failed_run_updates_existing_issue(self):
        self.event["workflow_run"]["conclusion"] = "failure"
        self.write_event()
        patches = []

        def handler(method, route, body, _raw):
            if method == "GET" and route == "/repos/o/r/pulls":
                return 200, [self.base_pr()]
            if method == "GET" and route == "/repos/o/r/actions/runs/123/jobs":
                return 200, [{"name": "tests", "conclusion": "failure", "html_url": "j"}]
            if method == "GET" and route == "/repos/o/r/issues":
                return 200, [{
                    "number": 9,
                    "title": f"Spec bump {self.spec_sha} failing CI",
                    "body": "old",
                }]
            if method == "PATCH" and route == "/repos/o/r/issues/9":
                patches.append(body)
                return 200, {}
            return 404, {"message": "not found"}

        rc, output, _ = self.run_script(handler)
        self.assertEqual(rc, 0)
        self.assertEqual(len(patches), 1)
        self.assertEqual(patches[0]["state"], "open")
        self.assertIn("tests (failure)", patches[0]["body"])
        self.assertIn("updated issue #9", output)

    def test_cancelled_run_leaves_pr_alone_without_issue(self):
        self.event["workflow_run"]["conclusion"] = "cancelled"
        self.write_event()

        def handler(method, route, body, _raw):
            if method == "GET" and route == "/repos/o/r/pulls":
                return 200, [self.base_pr()]
            if method == "GET" and route == "/repos/o/r/actions/runs/123/jobs":
                return 200, [{"name": "build", "conclusion": "cancelled", "html_url": "u"}]
            return 404, {"message": "not found"}

        rc, output, requests = self.run_script(handler)
        self.assertEqual(rc, 0)
        self.assertIn("leaving PR #7 open", output)
        self.assertFalse([r for r in requests if r["method"] in ("POST", "PATCH", "PUT")])

    def test_other_branch_is_ignored_before_api(self):
        self.event["workflow_run"]["head_branch"] = "feature/thing"
        self.write_event()
        rc, output, requests = self.run_script(lambda *a: (500, {}))
        self.assertEqual(rc, 0)
        self.assertIn("not a spec-bump branch", output)
        self.assertEqual(requests, [])


class DartAutoReleaseTests(unittest.TestCase):
    def setUp(self):
        self.module = load_script("dart_auto_release_script", "dart-auto-release.py")
        self.tmp = tempfile.TemporaryDirectory(prefix="dart-release-test-")
        self.root = Path(self.tmp.name)
        self.origin = init_repo(self.root / "origin.git", bare=True)
        self.repo = init_repo(self.root / "repo")
        dart = self.repo / "spec" / "dart"
        (dart / "lib" / "src").mkdir(parents=True)
        (dart / "pubspec.yaml").write_text(
            "name: ax25sdl\nversion: 0.1.0\nenvironment:\n  sdk: ^3.0.0\n", encoding="utf-8")
        (dart / "CHANGELOG.md").write_text(
            "## 0.1.0\n\n- Initial release.\n", encoding="utf-8")
        for name in ("ax25_action_verb.g.dart", "ax25_guard.g.dart", "ax25_event.g.dart"):
            (dart / "lib" / "src" / name).write_text(f"// {name} v1\n", encoding="utf-8")
        (dart / "lib" / "src" / "state.g.dart").write_text("// state v1\n", encoding="utf-8")
        git(self.repo, "add", "-A")
        self.ax25spec_sha = "b" * 40
        git(self.repo, "update-index", "--add", "--cacheinfo", "160000",
            self.ax25spec_sha, "ax25spec")
        git(self.repo, "commit", "-q", "-m", "initial")
        self.base = git(self.repo, "rev-parse", "HEAD")
        git(self.repo, "remote", "add", "origin", str(self.origin))
        git(self.repo, "push", "-q", "-u", "origin", "main")

    def tearDown(self):
        self.tmp.cleanup()

    def run_dry(self):
        old_argv = sys.argv
        old_base = self.module.BASE_COMMIT
        old_env = os.environ.copy()
        try:
            self.module.BASE_COMMIT = self.base
            for key in ("GH_TOKEN", "APP_SLUG", "BOT_NAME", "BOT_EMAIL"):
                os.environ.pop(key, None)
            sys.argv = ["dart-auto-release.py", "--repo", str(self.repo), "--dry-run"]
            with contextlib.redirect_stdout(io.StringIO()) as out:
                self.assertEqual(self.module.main(), 0)
            return out.getvalue()
        finally:
            self.module.BASE_COMMIT = old_base
            sys.argv = old_argv
            os.environ.clear()
            os.environ.update(old_env)

    def test_unchanged_history_is_current_and_tags_initial_base(self):
        output = self.run_dry()
        self.assertIn("0.1.0 is current, nothing to release", output)
        self.assertIn("would tag dart-v0.1.0", output)
        self.assertEqual(git(self.repo, "status", "--porcelain", "--", "spec/dart"), "")
        self.assertEqual(git(self.repo, "tag", "--list", "dart-v*"), "")

    def commit_dart(self, message):
        git(self.repo, "add", "spec/dart")
        git(self.repo, "commit", "-q", "-m", message)
        return git(self.repo, "rev-parse", "HEAD")

    def test_table_change_is_patch_bump(self):
        (self.repo / "spec" / "dart" / "lib" / "src" / "state.g.dart").write_text(
            "// state v2\n", encoding="utf-8")
        self.commit_dart("regenerate tables")
        output = self.run_dry()
        self.assertIn("would cut 0.1.0 -> 0.1.1 (patch: generated tables changed)", output)
        self.assertIn(self.ax25spec_sha, output)
        self.assertEqual(git(self.repo, "tag", "--list", "dart-v*"), "")

    def test_closed_set_change_is_minor_bump(self):
        (self.repo / "spec" / "dart" / "lib" / "src" / "ax25_guard.g.dart").write_text(
            "// ax25_guard.g.dart v2\n", encoding="utf-8")
        self.commit_dart("regenerate closed set")
        output = self.run_dry()
        self.assertIn("would cut 0.1.0 -> 0.2.0 (minor:", output)
        self.assertIn("ax25_guard.g.dart", output)

    def test_real_release_commits_as_bot_and_pushes_tags(self):
        (self.repo / "spec" / "dart" / "lib" / "src" / "ax25_event.g.dart").write_text(
            "// ax25_event.g.dart v2\n", encoding="utf-8")
        self.commit_dart("regenerate event enum")
        old_argv = sys.argv
        old_base = self.module.BASE_COMMIT
        old_env = os.environ.copy()
        try:
            self.module.BASE_COMMIT = self.base
            os.environ["GH_TOKEN"] = "test-token"
            os.environ["BOT_NAME"] = "release-bot[bot]"
            os.environ["BOT_EMAIL"] = "123+release-bot[bot]@users.noreply.github.com"
            os.environ.pop("APP_SLUG", None)
            sys.argv = ["dart-auto-release.py", "--repo", str(self.repo)]
            with contextlib.redirect_stdout(io.StringIO()) as out:
                self.assertEqual(self.module.main(), 0)
            self.assertIn("pushed tag dart-v0.2.0", out.getvalue())
        finally:
            self.module.BASE_COMMIT = old_base
            sys.argv = old_argv
            os.environ.clear()
            os.environ.update(old_env)

        remote_main = git(self.origin, "rev-parse", "refs/heads/main")
        self.assertEqual(git(self.repo, "rev-parse", "HEAD"), remote_main)
        self.assertEqual(git(self.origin, "show", f"{remote_main}:spec/dart/pubspec.yaml").splitlines()[1],
                         "version: 0.2.0")
        changelog = git(self.origin, "show", f"{remote_main}:spec/dart/CHANGELOG.md")
        self.assertTrue(changelog.startswith("## 0.2.0\n"))
        self.assertIn(f"ax25spec {self.ax25spec_sha}", changelog)
        self.assertIn("closed-set enums changed", changelog)
        self.assertEqual(git(self.origin, "rev-parse", "refs/tags/dart-v0.2.0"), remote_main)
        self.assertEqual(git(self.origin, "rev-parse", "refs/tags/dart-v0.1.0"), self.base)
        author = git(self.origin, "show", "-s", "--format=%an <%ae>", remote_main)
        self.assertEqual(author, "release-bot[bot] <123+release-bot[bot]@users.noreply.github.com>")


if __name__ == "__main__":
    unittest.main()
