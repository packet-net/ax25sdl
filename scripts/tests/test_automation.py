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
            f"printf '%s' \"${{GH_TOKEN-unset}}\" > '{self.root / 'dotnet-token'}'\n"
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
                    "user": {"login": "release-bot[bot]"},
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

    def bot_env(self, api):
        return self.script_env(
            base_url=api.url,
            GH_TOKEN="test-token",
            GITHUB_REPOSITORY="o/r",
            BOT_NAME="release-bot[bot]",
            BOT_EMAIL="123+release-bot[bot]@users.noreply.github.com",
        )

    def with_origin(self):
        origin = init_repo(self.root / "super-origin.git", bare=True)
        git(self.repo, "remote", "add", "origin", str(origin))
        git(self.repo, "push", "-q", "-u", "origin", "main")
        return origin

    def spec_pr(self, ref, user, repo="o/r", number=5, sha=None):
        return {
            "number": number,
            "title": "Advance ax25spec to old",
            "html_url": f"https://github.com/o/r/pull/{number}",
            "user": {"login": user},
            "head": {"ref": ref, "sha": sha or git(self.repo, "rev-parse", "main"),
                     "repo": {"full_name": repo} if repo else None},
        }

    def run_watch(self, handler, *args):
        with FakeGitHub(handler) as api:
            proc = run([sys.executable, str(SCRIPTS / "spec-watch.py"), "--repo", str(self.repo), *args],
                       env=self.bot_env(api), check=False)
            return proc, api.requests

    def test_prepare_phase_runs_codegen_without_a_token_and_publish_pushes(self):
        origin = self.with_origin()
        created = []

        def handler(method, route, body, _raw):
            if method == "GET" and route == "/repos/o/r/pulls":
                return 200, []
            if method == "POST" and route == "/repos/o/r/pulls":
                created.append(body)
                return 201, {"number": 42, "html_url": "https://github.com/o/r/pull/42"}
            return 404, {"message": "not found"}

        env = self.script_env()
        env.pop("GH_TOKEN", None)
        run([sys.executable, str(SCRIPTS / "spec-watch.py"), "--repo", str(self.repo),
             "--phase", "prepare"], env=env)
        self.assertEqual(git(origin, "branch", "--list", "spec-bump/*"), "")
        self.assertEqual(created, [])
        self.assertEqual((self.root / "dotnet-token").read_text(), "unset")
        with FakeGitHub(handler) as api:
            run([sys.executable, str(SCRIPTS / "spec-watch.py"), "--repo", str(self.repo),
                 "--phase", "publish"], env=self.bot_env(api))
        self.assertEqual(len(created), 1)
        self.assertTrue(git(origin, "rev-parse", f"refs/heads/spec-bump/{self.upstream[:7]}"))

    def test_prepare_phase_refuses_a_token(self):
        proc, _ = self.run_watch(lambda *a: (404, {}), "--phase", "prepare")
        self.assertNotEqual(proc.returncode, 0)
        self.assertIn("GH_TOKEN must not be set", proc.stderr)
        self.assertFalse(self.dotnet_marker.exists())

    def test_codegen_never_sees_the_token_in_a_single_run(self):
        self.with_origin()

        def handler(method, route, body, _raw):
            if route == "/repos/o/r/pulls" and method == "GET":
                return 200, []
            return 201, {"number": 1, "html_url": "x"}

        proc, _ = self.run_watch(handler)
        self.assertEqual(proc.returncode, 0, proc.stderr)
        self.assertEqual((self.root / "dotnet-token").read_text(), "unset")

    def test_non_bot_spec_bump_pr_is_not_updated(self):
        self.with_origin()
        git(self.repo, "branch", "spec-bump/oldbranch", "main")
        pushed = []

        def handler(method, route, body, _raw):
            if method == "GET" and route == "/repos/o/r/pulls":
                return 200, [self.spec_pr("spec-bump/oldbranch", "somebody")]
            if method in ("POST", "PATCH", "PUT"):
                pushed.append((method, route))
                return 201, {"number": 42, "html_url": "u"}
            return 404, {"message": "not found"}

        proc, _ = self.run_watch(handler)
        self.assertEqual(proc.returncode, 0, proc.stderr)
        self.assertEqual(pushed, [("POST", "/repos/o/r/pulls")])

    def test_fork_and_null_repo_spec_bump_prs_are_ignored(self):
        self.with_origin()
        pushed = []

        def handler(method, route, body, _raw):
            if method == "GET" and route == "/repos/o/r/pulls":
                return 200, [self.spec_pr("spec-bump/x", "release-bot[bot]", repo="evil/r", number=5),
                             self.spec_pr("spec-bump/y", "release-bot[bot]", repo=None, number=6)]
            if method in ("POST", "PATCH", "PUT"):
                pushed.append((method, route))
                return 201, {"number": 42, "html_url": "u"}
            return 404, {"message": "not found"}

        proc, _ = self.run_watch(handler)
        self.assertEqual(proc.returncode, 0, proc.stderr)
        self.assertEqual(pushed, [("POST", "/repos/o/r/pulls")])

    def test_non_bot_pr_on_the_target_branch_stops_the_run(self):
        origin = self.with_origin()
        branch = f"spec-bump/{self.upstream[:7]}"

        def handler(method, route, body, _raw):
            if method == "GET" and route == "/repos/o/r/pulls":
                return 200, [self.spec_pr(branch, "somebody")]
            return 404, {"message": "not found"}

        proc, requests = self.run_watch(handler)
        self.assertNotEqual(proc.returncode, 0)
        self.assertIn("not authored by", proc.stderr)
        self.assertEqual(git(origin, "branch", "--list", "spec-bump/*"), "")

    def test_closed_unmerged_bump_is_not_reopened(self):
        origin = self.with_origin()
        branch = f"spec-bump/{self.upstream[:7]}"

        def handler(method, route, body, raw):
            if method == "GET" and route == "/repos/o/r/pulls":
                if "state=closed" in raw:
                    pr = self.spec_pr(branch, "release-bot[bot]")
                    pr["merged_at"] = None
                    return 200, [pr]
                return 200, []
            return 404, {"message": "not found"}

        proc, requests = self.run_watch(handler)
        self.assertEqual(proc.returncode, 0, proc.stderr)
        self.assertIn("closed without merging", proc.stdout)
        self.assertEqual(git(origin, "branch", "--list", "spec-bump/*"), "")
        self.assertFalse([r for r in requests if r["method"] != "GET"])

    def test_dry_run_with_a_token_reads_the_open_prs_and_pushes_nothing(self):
        origin = self.with_origin()

        def handler(method, route, body, _raw):
            if method == "GET" and route == "/repos/o/r/pulls":
                return 200, []
            return 404, {"message": "not found"}

        proc, requests = self.run_watch(handler, "--dry-run")
        self.assertEqual(proc.returncode, 0, proc.stderr)
        self.assertIn(f"would create branch spec-bump/{self.upstream[:7]}", proc.stdout)
        self.assertTrue([r for r in requests if r["route"] == "/repos/o/r/pulls"])
        self.assertFalse([r for r in requests if r["method"] != "GET"])
        self.assertEqual(git(origin, "branch", "--list", "spec-bump/*"), "")

    def existing_pr_handler(self, old_sha, old_tree, patches):
        def handler(method, route, body, _raw):
            if method == "GET" and route == "/repos/o/r/pulls":
                return 200, [self.spec_pr("spec-bump/oldbranch", "release-bot[bot]", sha=old_sha)]
            if method == "GET" and route == f"/repos/o/r/git/commits/{old_sha}":
                return 200, {"tree": {"sha": old_tree}}
            if method == "PATCH" and route == "/repos/o/r/pulls/5":
                patches.append(body)
                return 200, {}
            return 404, {"message": "not found"}
        return handler

    def stale_bump_branch(self, origin, extra_name):
        """Push spec-bump/oldbranch with a commit that is not an ancestor of the new bump."""
        git(self.repo, "checkout", "-q", "-b", "spec-bump/oldbranch")
        (self.repo / extra_name).write_text("stale\n", encoding="utf-8")
        sha = commit_all(self.repo, "old bump")
        git(self.repo, "push", "-q", "origin", "spec-bump/oldbranch")
        tree = git(self.repo, "rev-parse", "HEAD^{tree}")
        git(self.repo, "checkout", "-q", "main")
        git(self.repo, "branch", "-D", "spec-bump/oldbranch")
        return sha, tree

    def test_existing_pr_branch_is_replaced_under_a_lease_even_when_not_a_fast_forward(self):
        origin = self.with_origin()
        old_sha, old_tree = self.stale_bump_branch(origin, "stale.txt")
        patches = []
        proc, _ = self.run_watch(self.existing_pr_handler(old_sha, old_tree, patches))
        self.assertEqual(proc.returncode, 0, proc.stderr)
        new_sha = git(origin, "rev-parse", "refs/heads/spec-bump/oldbranch")
        self.assertNotEqual(new_sha, old_sha)
        self.assertEqual(git(origin, "ls-tree", new_sha, "ax25spec").split()[2], self.upstream)
        self.assertEqual(len(patches), 1)

    def test_existing_pr_branch_that_moved_since_the_pr_was_read_is_not_overwritten(self):
        origin = self.with_origin()
        old_sha, old_tree = self.stale_bump_branch(origin, "stale.txt")
        other = self.root / "other"
        run(["git", "clone", "-q", str(origin), str(other)])
        git(other, "config", "user.name", "Other")
        git(other, "config", "user.email", "o@example.com")
        git(other, "checkout", "-q", "spec-bump/oldbranch")
        (other / "extra.txt").write_text("someone else\n", encoding="utf-8")
        moved = commit_all(other, "someone pushes to the bump branch")
        git(other, "push", "-q", "origin", "spec-bump/oldbranch")
        patches = []
        proc, _ = self.run_watch(self.existing_pr_handler(old_sha, old_tree, patches))
        self.assertNotEqual(proc.returncode, 0)
        self.assertEqual(git(origin, "rev-parse", "refs/heads/spec-bump/oldbranch"), moved)
        self.assertEqual(patches, [])

    def test_leftover_branch_without_a_pr_is_replaced_under_a_lease(self):
        origin = self.with_origin()
        branch = f"spec-bump/{self.upstream[:7]}"
        git(self.repo, "checkout", "-q", "-b", branch)
        (self.repo / "stale.txt").write_text("stale\n", encoding="utf-8")
        commit_all(self.repo, "stale leftover bump")
        git(self.repo, "push", "-q", "origin", branch)
        git(self.repo, "checkout", "-q", "main")
        git(self.repo, "branch", "-D", branch)

        def handler(method, route, body, _raw):
            if method == "GET" and route == "/repos/o/r/pulls":
                return 200, []
            if method == "POST" and route == "/repos/o/r/pulls":
                return 201, {"number": 42, "html_url": "u"}
            return 404, {"message": "not found"}

        proc, _ = self.run_watch(handler)
        self.assertEqual(proc.returncode, 0, proc.stderr)
        sha = git(origin, "rev-parse", f"refs/heads/{branch}")
        self.assertEqual(git(origin, "ls-tree", sha, "ax25spec").split()[2], self.upstream)


class TokenGitHardeningTests(unittest.TestCase):
    """Git commands that carry the token ignore the runner's git config and the workspace hooks."""

    def setUp(self):
        self.common = load_script("automation_common_script", "automation_common.py")
        self.tmp = tempfile.TemporaryDirectory(prefix="hardening-test-")
        self.root = Path(self.tmp.name)
        self.home = self.root / "home"
        self.home.mkdir()
        self.old_env = os.environ.copy()
        os.environ["HOME"] = str(self.home)
        os.environ.pop("XDG_CONFIG_HOME", None)
        os.environ.pop("GIT_CONFIG_GLOBAL", None)
        os.environ.pop("GIT_CONFIG_NOSYSTEM", None)

    def tearDown(self):
        os.environ.clear()
        os.environ.update(self.old_env)
        self.tmp.cleanup()

    def hook(self, directory, name, marker):
        directory.mkdir(parents=True, exist_ok=True)
        write_executable(directory / name, f'#!/bin/sh\ntouch "{marker}"\nexit 0\n')

    def helper_config(self, marker):
        return f'[credential]\n\thelper = "!f() {{ touch {marker}; }}; f"\n'

    def test_planted_hooks_are_not_run_by_a_token_push(self):
        origin = init_repo(self.root / "origin.git", bare=True)
        repo = init_repo(self.root / "repo")
        (repo / "a.txt").write_text("a\n", encoding="utf-8")
        commit_all(repo, "a")
        git(repo, "remote", "add", "origin", str(origin))
        local, global_ = self.root / "local-pre-push", self.root / "global-pre-push"
        self.hook(repo / ".git" / "hooks", "pre-push", local)
        self.hook(self.home / "hooks", "pre-push", global_)
        (self.home / ".gitconfig").write_text(
            f"[core]\n\thooksPath = {self.home / 'hooks'}\n", encoding="utf-8")
        self.common.push_with_token(repo, "HEAD:refs/heads/main", "tok")
        self.assertEqual(git(origin, "rev-parse", "refs/heads/main"), git(repo, "rev-parse", "HEAD"))
        self.assertFalse(local.exists(), "the workspace pre-push hook ran")
        self.assertFalse(global_.exists(), "the global pre-push hook ran")
        # Control: the same hooks do run for an ordinary git push, so the test can fail.
        git(repo, "push", "-q", "origin", "HEAD:refs/heads/other")
        self.assertTrue(global_.exists())

    def test_global_git_config_is_ignored_by_a_token_push(self):
        origin = init_repo(self.root / "origin.git", bare=True)
        repo = init_repo(self.root / "repo")
        (repo / "a.txt").write_text("a\n", encoding="utf-8")
        commit_all(repo, "a")
        git(repo, "remote", "add", "origin", str(origin))
        (self.home / ".gitconfig").write_text(
            f'[url "{self.root / "nowhere.git"}"]\n\tinsteadOf = {origin}\n', encoding="utf-8")
        self.common.push_with_token(repo, "HEAD:refs/heads/main", "tok")
        self.assertEqual(git(origin, "rev-parse", "refs/heads/main"), git(repo, "rev-parse", "HEAD"))
        # Control: the global rewrite does apply to an ordinary git push.
        self.assertNotEqual(run(["git", "-C", str(repo), "push", "origin", "HEAD:refs/heads/x"],
                                check=False).returncode, 0)

    def test_credential_helpers_from_global_or_repo_config_are_not_invoked(self):
        calls = []

        class Handler(BaseHTTPRequestHandler):
            def log_message(self, fmt, *args):
                pass

            def do_GET(self):
                calls.append(self.path)
                self.send_response(401)
                self.send_header("WWW-Authenticate", 'Basic realm="x"')
                self.send_header("Content-Length", "0")
                self.end_headers()

        httpd = ThreadingHTTPServer(("127.0.0.1", 0), Handler)
        thread = threading.Thread(target=httpd.serve_forever, daemon=True)
        thread.start()
        try:
            repo = init_repo(self.root / "repo")
            git(repo, "remote", "add", "origin", f"http://127.0.0.1:{httpd.server_address[1]}/o/r.git")
            global_mark, local_mark = self.root / "global-helper", self.root / "local-helper"
            (self.home / ".gitconfig").write_text(self.helper_config(global_mark), encoding="utf-8")
            with open(repo / ".git" / "config", "a", encoding="utf-8") as fh:
                fh.write(self.helper_config(local_mark))
            with self.assertRaises(self.common.AutomationError):
                self.common.remote_ref_sha(repo, "refs/tags/x", "tok")
            self.assertTrue(calls, "the server was never asked")
            self.assertFalse(global_mark.exists(), "the global credential helper ran")
            self.assertFalse(local_mark.exists(), "the repository credential helper ran")
            # Control: an ordinary git call does invoke the helpers.
            run(["git", "-C", str(repo), "ls-remote", "origin"], check=False,
                env={**os.environ, "GIT_TERMINAL_PROMPT": "0"})
            self.assertTrue(global_mark.exists() and local_mark.exists())
        finally:
            httpd.shutdown()
            httpd.server_close()
            thread.join(timeout=5)


BOT = "release-bot[bot]"
BOT_EMAIL = "123+release-bot[bot]@users.noreply.github.com"


def jobs_response(jobs):
    """The real shape of GET /actions/runs/{id}/jobs: an object, not a list."""
    return {"total_count": len(jobs), "jobs": jobs}


def pr_files(*names, status="modified"):
    """The real shape of GET /pulls/{n}/files (previous_filename only appears on renames)."""
    return [{"filename": n, "status": status, "additions": 1, "deletions": 1, "changes": 2,
             "sha": "f" * 40} for n in names]


GOOD_FILES = ("ax25spec", "spec/dart/lib/src/ax25_guard.g.dart", "spec/ts/src/ax25sdl/a.ts",
              "spec/json/x.json")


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
                "event": "pull_request",
                "path": ".github/workflows/ci.yml",
                "status": "completed",
                "conclusion": "success",
                "head_branch": "spec-bump/aaaaaaa",
                "head_sha": self.head_sha,
                "head_repository": {"full_name": "o/r"},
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

    def run_script(self, handler, *args, env=None):
        old_argv = sys.argv
        old_env = os.environ.copy()
        try:
            with FakeGitHub(handler) as api, contextlib.redirect_stdout(io.StringIO()) as out:
                os.environ["GITHUB_EVENT_PATH"] = str(self.event_file)
                os.environ["GITHUB_REPOSITORY"] = "o/r"
                os.environ["GITHUB_API_URL"] = api.url
                os.environ["GH_TOKEN"] = "test-token"
                for key in ("BOT_NAME", "GIT_AUTHOR_NAME", "APP_SLUG"):
                    os.environ.pop(key, None)
                os.environ["APP_SLUG"] = BOT[:-len("[bot]")]
                os.environ.update(env or {})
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
            "state": "open",
            "user": {"login": BOT, "type": "Bot"},
            "changed_files": len(GOOD_FILES),
            "base": {"ref": "main", "repo": {"full_name": "o/r"}},
            "head": {"ref": "spec-bump/aaaaaaa", "sha": self.head_sha,
                     "repo": {"full_name": "o/r"}},
        }

    def make_handler(self, pr=None, jobs=None, files=GOOD_FILES, merges=None, issues=None,
                     issue_calls=None):
        pr = pr if pr is not None else self.base_pr()
        jobs = jobs if jobs is not None else [
            {"name": "build", "conclusion": "success", "html_url": "u1"},
            {"name": "main-only", "conclusion": "skipped", "html_url": "u2"},
        ]
        merges = merges if merges is not None else []
        issues = issues if issues is not None else []
        issue_calls = issue_calls if issue_calls is not None else []

        def handler(method, route, body, raw):
            if method == "GET" and route == "/repos/o/r/pulls":
                # The real list endpoint has no changed_files (checked live); only the single-PR one does.
                return 200, [{k: v for k, v in pr.items() if k != "changed_files"}]
            if method == "GET" and route == "/repos/o/r/pulls/7":
                return 200, pr
            if method == "GET" and route == "/repos/o/r/actions/runs/123/jobs":
                self.assertIn("filter=latest", raw)
                query = dict(q.split("=") for q in urlsplit(raw).query.split("&"))
                page = int(query["page"])
                size = int(query["per_page"])
                return 200, {"total_count": len(jobs), "jobs": jobs[(page - 1) * size:page * size]}
            if method == "GET" and route == "/repos/o/r/pulls/7/files":
                query = dict(q.split("=") for q in urlsplit(raw).query.split("&"))
                page = int(query["page"])
                size = int(query["per_page"])
                listed = pr_files(*files) if files and isinstance(files[0], str) else list(files)
                return 200, listed[(page - 1) * size:page * size]
            if method == "PUT" and route == "/repos/o/r/pulls/7/merge":
                merges.append(body)
                return 200, {"merged": True, "sha": "2" * 40, "message": "Pull Request successfully merged"}
            if method == "GET" and route == "/repos/o/r/issues":
                return 200, issues
            if route.startswith("/repos/o/r/issues"):
                issue_calls.append((method, route, body))
                if method == "POST" and route == "/repos/o/r/issues":
                    return 201, {"number": 11, "html_url": "https://github.com/o/r/issues/11"}
                return 200, {}
            return 404, {"message": "not found"}

        return handler

    def assert_not_merged(self, rc, output, requests, expect_text):
        self.assertEqual(rc, 0)
        self.assertIn(expect_text, output)
        self.assertFalse([r for r in requests if r["method"] in ("PUT", "POST", "PATCH")])

    def test_green_run_with_matching_head_squash_merges(self):
        merges = []
        rc, output, requests = self.run_script(self.make_handler(merges=merges))
        self.assertEqual(rc, 0)
        self.assertEqual(len(merges), 1)
        self.assertEqual(merges[0]["merge_method"], "squash")
        self.assertEqual(merges[0]["sha"], self.head_sha)
        self.assertIn("merged PR #7", output)
        self.assertEqual(requests[0]["auth"], "Bearer test-token")

    def test_jobs_are_read_from_every_page_and_a_late_failure_blocks_the_merge(self):
        jobs = [{"name": f"job{n}", "conclusion": "success"} for n in range(130)]
        jobs[125] = {"name": "late", "conclusion": "failure", "html_url": "u"}
        merges = []
        rc, output, requests = self.run_script(self.make_handler(jobs=jobs, merges=merges))
        self.assertEqual(merges, [])
        pages = [r["query"] for r in requests if r["route"].endswith("/jobs")]
        self.assertEqual(len(pages), 2)

    def test_green_run_does_not_merge_when_pr_head_moved(self):
        pr = self.base_pr()
        pr["head"]["sha"] = "9" * 40
        merges = []
        rc, output, _ = self.run_script(self.make_handler(pr=pr, merges=merges))
        self.assertEqual(rc, 0)
        self.assertIn("differs from run head", output)
        self.assertEqual(merges, [])

    def test_fork_pr_is_never_merged(self):
        pr = self.base_pr()
        pr["head"]["repo"] = {"full_name": "evil/r"}
        rc, output, requests = self.run_script(self.make_handler(pr=pr))
        self.assert_not_merged(rc, output, requests, "nothing to do")

    def test_deleted_fork_with_null_head_repo_is_never_merged(self):
        pr = self.base_pr()
        pr["head"]["repo"] = None
        rc, output, requests = self.run_script(self.make_handler(pr=pr))
        self.assert_not_merged(rc, output, requests, "nothing to do")

    def test_run_from_a_fork_is_never_merged(self):
        self.event["workflow_run"]["head_repository"] = {"full_name": "evil/r"}
        self.write_event()
        rc, output, requests = self.run_script(self.make_handler())
        self.assert_not_merged(rc, output, requests, "run head repository is not this repository")

    def test_run_with_null_head_repository_is_never_merged(self):
        self.event["workflow_run"]["head_repository"] = None
        self.write_event()
        rc, output, requests = self.run_script(self.make_handler())
        self.assert_not_merged(rc, output, requests, "run head repository is not this repository")

    def test_pr_by_a_non_bot_author_is_never_merged(self):
        pr = self.base_pr()
        pr["user"] = {"login": "somebody", "type": "User"}
        rc, output, requests = self.run_script(self.make_handler(pr=pr))
        self.assert_not_merged(rc, output, requests, f"PR author is not {BOT}")

    def test_run_of_another_workflow_is_never_merged(self):
        self.event["workflow_run"]["path"] = ".github/workflows/other.yml"
        self.write_event()
        rc, output, requests = self.run_script(self.make_handler())
        self.assert_not_merged(rc, output, requests, "not .github/workflows/ci.yml")

    def test_push_event_run_is_never_merged(self):
        self.event["workflow_run"]["event"] = "push"
        self.write_event()
        rc, output, requests = self.run_script(self.make_handler())
        self.assert_not_merged(rc, output, requests, "not pull_request")

    def test_pr_not_targeting_main_is_never_merged(self):
        pr = self.base_pr()
        pr["base"]["ref"] = "release"
        rc, output, requests = self.run_script(self.make_handler(pr=pr))
        self.assert_not_merged(rc, output, requests, "does not target main")

    def test_extra_file_touched_blocks_the_merge(self):
        files = GOOD_FILES + (".github/workflows/ci.yml",)
        pr = self.base_pr()
        pr["changed_files"] = len(files)
        rc, output, requests = self.run_script(self.make_handler(pr=pr, files=files))
        self.assert_not_merged(rc, output, requests, "unexpected path .github/workflows/ci.yml")

    def test_script_and_codegen_paths_block_the_merge(self):
        for extra in ("scripts/spec-bump-merge.py", "codegen/src/x.cs", ".gitmodules",
                      "spectacular/x", "spec/README.md", "docs/a.md"):
            files = GOOD_FILES + (extra,)
            pr = self.base_pr()
            pr["changed_files"] = len(files)
            rc, output, requests = self.run_script(self.make_handler(pr=pr, files=files))
            self.assert_not_merged(rc, output, requests, f"unexpected path {extra}")

    def test_rename_out_of_an_allowed_path_blocks_the_merge(self):
        listed = pr_files(*GOOD_FILES)
        listed.append({"filename": "spec/c/x.c", "previous_filename": "scripts/evil.py",
                       "status": "renamed"})
        pr = self.base_pr()
        pr["changed_files"] = len(listed)
        rc, output, requests = self.run_script(self.make_handler(pr=pr, files=listed))
        self.assert_not_merged(rc, output, requests, "unexpected path scripts/evil.py")

    def test_pr_without_the_pin_change_is_never_merged(self):
        files = ("spec/dart/lib/src/ax25_guard.g.dart",)
        pr = self.base_pr()
        pr["changed_files"] = 1
        rc, output, requests = self.run_script(self.make_handler(pr=pr, files=files))
        self.assert_not_merged(rc, output, requests, "the ax25spec pin is not changed")

    def test_pin_removed_or_added_is_not_a_bump(self):
        listed = pr_files("ax25spec", status="removed") + pr_files("spec/c/a.c")
        pr = self.base_pr()
        pr["changed_files"] = 2
        rc, output, requests = self.run_script(self.make_handler(pr=pr, files=listed))
        self.assert_not_merged(rc, output, requests, "ax25spec is removed, not modified")

    def test_the_pr_is_read_from_the_single_pr_endpoint_for_its_file_count(self):
        merges = []
        rc, output, requests = self.run_script(self.make_handler(merges=merges))
        self.assertEqual(len(merges), 1)
        self.assertIn("/repos/o/r/pulls/7", [r["route"] for r in requests])

    def test_pr_without_a_changed_files_count_is_never_merged(self):
        pr = self.base_pr()
        del pr["changed_files"]
        rc, output, requests = self.run_script(self.make_handler(pr=pr))
        self.assert_not_merged(rc, output, requests, "no changed_files count")

    def test_pr_with_3000_changed_files_is_never_merged(self):
        files = ("ax25spec",) + tuple(f"spec/c/f{n}.c" for n in range(2999))
        pr = self.base_pr()
        pr["changed_files"] = len(files)
        rc, output, requests = self.run_script(self.make_handler(pr=pr, files=files))
        self.assert_not_merged(rc, output, requests, "too many")

    def test_head_that_moved_since_the_list_is_caught_by_the_fresh_read(self):
        pr = self.base_pr()
        stale = {k: v for k, v in pr.items() if k != "changed_files"}
        fresh = self.base_pr()
        fresh["head"]["sha"] = "9" * 40
        handler = self.make_handler(pr=fresh)

        def wrapped(method, route, body, raw):
            if method == "GET" and route == "/repos/o/r/pulls":
                return 200, [stale]
            return handler(method, route, body, raw)

        rc, output, requests = self.run_script(wrapped)
        self.assert_not_merged(rc, output, requests, "differs from run head")

    def test_bot_login_comes_only_from_app_slug(self):
        pr = self.base_pr()
        pr["user"] = {"login": "attacker[bot]", "type": "Bot"}
        for env in ({"BOT_NAME": "attacker[bot]"}, {"GIT_AUTHOR_NAME": "attacker[bot]"}):
            rc, output, requests = self.run_script(self.make_handler(pr=pr), env=env)
            self.assert_not_merged(rc, output, requests, f"PR author is not {BOT}")

    def test_missing_app_slug_is_an_error_even_with_a_bot_name(self):
        def run_without_slug():
            old_env = os.environ.copy()
            try:
                os.environ.pop("APP_SLUG", None)
                os.environ["BOT_NAME"] = BOT
                return self.module.app_bot_login(slug_only=True)
            finally:
                os.environ.clear()
                os.environ.update(old_env)
        with self.assertRaises(self.module.AutomationError):
            run_without_slug()

    def test_truncated_file_list_blocks_the_merge(self):
        pr = self.base_pr()
        pr["changed_files"] = len(GOOD_FILES) + 5
        rc, output, requests = self.run_script(self.make_handler(pr=pr))
        self.assert_not_merged(rc, output, requests, "reports")

    def test_job_list_missing_jobs_blocks_the_merge(self):
        def handler(method, route, body, raw):
            if route.endswith("/jobs"):
                page = int(dict(q.split("=") for q in urlsplit(raw).query.split("&"))["page"])
                return 200, {"total_count": 3,
                             "jobs": [{"name": "a", "conclusion": "success"}] if page == 1 else []}
            return self.make_handler()(method, route, body, raw)
        with self.assertRaises(self.module.AutomationError):
            self.run_script(handler)

    def test_successful_merge_closes_that_bumps_failing_issue(self):
        issue_calls = []
        issues = [{"number": 9, "title": f"Spec bump {self.spec_sha} failing CI", "body": "old"},
                  {"number": 10, "title": "Spec bump bbbb failing CI", "body": "other"}]
        rc, output, _ = self.run_script(self.make_handler(issues=issues, issue_calls=issue_calls))
        self.assertIn("closed issue #9", output)
        self.assertIn(("PATCH", "/repos/o/r/issues/9", {"state": "closed"}), issue_calls)
        self.assertFalse([c for c in issue_calls if "/10" in c[1]])

    def test_failed_run_opens_issue_with_failing_jobs_and_run_link(self):
        self.event["workflow_run"]["conclusion"] = "failure"
        self.write_event()
        calls = []
        jobs = [
            {"name": "build", "conclusion": "success", "html_url": "u1"},
            {"name": "codegen drift", "conclusion": "failure",
             "html_url": "https://github.com/o/r/actions/runs/1230/job/2"},
            {"name": "tests", "conclusion": "cancelled", "html_url": "u3"},
        ]
        merges = []
        rc, output, _ = self.run_script(self.make_handler(jobs=jobs, issue_calls=calls, merges=merges))
        posts = [c[2] for c in calls if c[0] == "POST"]
        self.assertEqual(merges, [])
        self.assertEqual(len(posts), 1)
        self.assertEqual(posts[0]["title"], f"Spec bump {self.spec_sha} failing CI")
        self.assertIn("codegen drift (failure)", posts[0]["body"])
        self.assertIn("tests (cancelled)", posts[0]["body"])
        self.assertIn("Run: https://github.com/o/r/actions/runs/123", posts[0]["body"])
        self.assertNotIn("build (success)", posts[0]["body"])
        self.assertIn("opened issue #11", output)

    def test_failed_run_from_a_fork_creates_no_issue(self):
        self.event["workflow_run"]["conclusion"] = "failure"
        self.event["workflow_run"]["head_repository"] = {"full_name": "evil/r"}
        self.write_event()
        rc, output, requests = self.run_script(self.make_handler())
        self.assert_not_merged(rc, output, requests, "refusing to act")

    def test_failed_run_updates_existing_issue(self):
        self.event["workflow_run"]["conclusion"] = "failure"
        self.write_event()
        calls = []
        issues = [{"number": 9, "title": f"Spec bump {self.spec_sha} failing CI", "body": "old"}]
        jobs = [{"name": "tests", "conclusion": "failure", "html_url": "j"}]
        rc, output, _ = self.run_script(self.make_handler(jobs=jobs, issues=issues, issue_calls=calls))
        patches = [c[2] for c in calls if c[0] == "PATCH"]
        self.assertEqual(len(patches), 1)
        self.assertEqual(patches[0]["state"], "open")
        self.assertIn("tests (failure)", patches[0]["body"])
        self.assertIn("updated issue #9", output)

    def test_cancelled_run_leaves_pr_alone_without_issue(self):
        self.event["workflow_run"]["conclusion"] = "cancelled"
        self.write_event()
        jobs = [{"name": "build", "conclusion": "cancelled", "html_url": "u"}]
        rc, output, requests = self.run_script(self.make_handler(jobs=jobs))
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

    def test_unchanged_history_is_current_and_creates_no_tag(self):
        output = self.run_dry()
        self.assertIn("0.1.0 is current, nothing to release", output)
        self.assertNotIn("dart-v0.1.0", output)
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
            self.assertIn("pushed main and tag dart-v0.2.0", out.getvalue())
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
        self.assertEqual(git(self.origin, "tag", "--list", "dart-v*"), "dart-v0.2.0")
        self.assertEqual(git(self.repo, "tag", "--list", "dart-v*"), "dart-v0.2.0")
        author = git(self.origin, "show", "-s", "--format=%an <%ae>", remote_main)
        self.assertEqual(author, "release-bot[bot] <123+release-bot[bot]@users.noreply.github.com>")

    def real_run(self, api=None, extra_args=()):
        old_argv = sys.argv
        old_base = self.module.BASE_COMMIT
        old_env = os.environ.copy()
        try:
            self.module.BASE_COMMIT = self.base
            os.environ["GH_TOKEN"] = "test-token"
            os.environ["BOT_NAME"] = "release-bot[bot]"
            os.environ["BOT_EMAIL"] = "123+release-bot[bot]@users.noreply.github.com"
            os.environ.pop("APP_SLUG", None)
            if api is not None:
                os.environ["GITHUB_API_URL"] = api.url
                os.environ["GITHUB_REPOSITORY"] = "o/r"
            sys.argv = ["dart-auto-release.py", "--repo", str(self.repo), *extra_args]
            with contextlib.redirect_stdout(io.StringIO()) as out:
                try:
                    rc = self.module.main()
                    err = None
                except self.module.AutomationError as exc:
                    rc, err = 1, str(exc)
            return rc, out.getvalue(), err
        finally:
            self.module.BASE_COMMIT = old_base
            sys.argv = old_argv
            os.environ.clear()
            os.environ.update(old_env)

    def change_table(self, text="// state v2\n"):
        (self.repo / "spec" / "dart" / "lib" / "src" / "state.g.dart").write_text(text, encoding="utf-8")
        return self.commit_dart("regenerate tables")

    def issue_api(self, posts):
        def handler(method, route, body, _raw):
            if method == "GET" and route == "/repos/o/r/issues":
                return 200, []
            if method == "POST" and route == "/repos/o/r/issues":
                posts.append(body)
                return 201, {"number": 3, "html_url": "https://github.com/o/r/issues/3"}
            return 404, {"message": "not found"}
        return FakeGitHub(handler)

    def test_version_is_cut_from_the_newest_tag_when_pubspec_is_behind(self):
        git(self.repo, "tag", "dart-v0.1.0", self.base)
        git(self.repo, "tag", "dart-v0.3.0", self.base)
        self.change_table()
        output = self.run_dry()
        self.assertIn("would cut 0.3.0 -> 0.3.1 (patch:", output)

    def test_version_is_cut_from_pubspec_when_it_is_ahead_of_the_tags(self):
        git(self.repo, "tag", "dart-v0.1.0", self.base)
        pubspec = self.repo / "spec" / "dart" / "pubspec.yaml"
        pubspec.write_text(pubspec.read_text().replace("0.1.0", "0.4.0"), encoding="utf-8")
        self.commit_dart("pubspec ahead")
        self.change_table()
        self.assertIn("would cut 0.4.0 -> 0.4.1 (patch:", self.run_dry())

    def test_existing_remote_tag_refuses_the_release_and_raises_an_issue(self):
        self.change_table()
        other = self.root / "other"
        run(["git", "clone", "-q", str(self.origin), str(other)])
        git(other, "tag", "dart-v0.1.1", self.base)
        git(other, "push", "-q", "origin", "dart-v0.1.1")
        posts = []
        with self.issue_api(posts) as api:
            rc, out, err = self.real_run(api)
        self.assertEqual(rc, 1)
        self.assertIn("dart-v0.1.1 already exists on the remote", err)
        self.assertEqual([p["title"] for p in posts], ["Automatic Dart release failed: dart-v0.1.1"])
        self.assertEqual(git(self.origin, "rev-parse", "refs/heads/main"), self.base)

    def test_existing_remote_tag_is_caught_before_any_push(self):
        self.change_table()
        other = self.root / "other"
        run(["git", "clone", "-q", str(self.origin), str(other)])
        git(other, "tag", "dart-v0.1.1", self.base)
        git(other, "push", "-q", "origin", "dart-v0.1.1")
        pushes = self.root / "pushes"
        hook = self.origin / "hooks" / "pre-receive"
        hook.write_text(f'#!/bin/sh\necho push >> "{pushes}"\ncat >/dev/null\nexit 0\n')
        hook.chmod(0o755)
        rc, out, err = self.real_run()
        self.assertEqual(rc, 1)
        self.assertIn("dart-v0.1.1 already exists on the remote", err)
        self.assertNotIn("push failed", out)
        self.assertFalse(pushes.exists())

    def test_tag_created_remotely_during_the_failed_push_is_caught_before_the_retry(self):
        self.change_table()
        marker = self.root / "first-push-seen"
        hook = self.origin / "hooks" / "pre-receive"
        hook.write_text(
            f'#!/bin/sh\ncat >/dev/null\n'
            f'if [ ! -e "{marker}" ]; then touch "{marker}"; '
            f'mkdir -p refs/tags; echo {self.base} > "$GIT_DIR/refs/tags/dart-v0.1.1"; exit 1; fi\nexit 0\n')
        hook.chmod(0o755)
        pushes = []
        with self.issue_api(pushes) as api:
            rc, out, err = self.real_run(api)
        self.assertEqual(rc, 1)
        self.assertIn("push failed", out)
        self.assertIn("dart-v0.1.1 already exists on the remote", err)
        self.assertEqual(git(self.origin, "rev-parse", "refs/heads/main"), self.base)
        self.assertEqual(git(self.origin, "rev-parse", "refs/tags/dart-v0.1.1"), self.base)

    def test_main_and_tag_are_pushed_atomically(self):
        self.change_table()
        hook = self.origin / "hooks" / "update"
        hook.write_text('#!/bin/sh\ncase "$1" in refs/tags/dart-v0.1.1) exit 1;; esac\nexit 0\n')
        hook.chmod(0o755)
        posts = []
        with self.issue_api(posts) as api:
            rc, out, err = self.real_run(api)
        self.assertEqual(rc, 1)
        self.assertEqual(git(self.origin, "rev-parse", "refs/heads/main"), self.base)
        self.assertEqual(len(posts), 1)

    def test_rejected_push_is_rebased_and_retried_once(self):
        self.change_table()
        other = self.root / "other"
        run(["git", "clone", "-q", str(self.origin), str(other)])
        git(other, "config", "user.name", "Other")
        git(other, "config", "user.email", "o@example.com")
        (other / "README.md").write_text("hi\n", encoding="utf-8")
        commit_all(other, "unrelated commit lands on main first")
        git(other, "push", "-q", "origin", "main")
        moved = git(other, "rev-parse", "HEAD")
        rc, out, err = self.real_run()
        self.assertEqual((rc, err), (0, None))
        remote_main = git(self.origin, "rev-parse", "refs/heads/main")
        self.assertEqual(git(self.origin, "rev-parse", f"{remote_main}^^"), moved)
        self.assertEqual(git(self.origin, "rev-parse", "refs/tags/dart-v0.1.1"), remote_main)
        self.assertEqual(git(self.origin, "show", f"{remote_main}:spec/dart/pubspec.yaml").splitlines()[1],
                         "version: 0.1.1")

    def test_rebase_conflict_raises_an_issue_and_leaves_main_alone(self):
        self.change_table()
        other = self.root / "other"
        run(["git", "clone", "-q", str(self.origin), str(other)])
        git(other, "config", "user.name", "Other")
        git(other, "config", "user.email", "o@example.com")
        pubspec = other / "spec" / "dart" / "pubspec.yaml"
        pubspec.write_text(pubspec.read_text().replace("0.1.0", "0.1.5"), encoding="utf-8")
        commit_all(other, "someone bumps the pubspec")
        git(other, "push", "-q", "origin", "main")
        moved = git(other, "rev-parse", "HEAD")
        posts = []
        with self.issue_api(posts) as api:
            rc, out, err = self.real_run(api)
        self.assertEqual(rc, 1)
        self.assertEqual(git(self.origin, "rev-parse", "refs/heads/main"), moved)
        self.assertEqual(git(self.origin, "tag", "--list", "dart-v0.1.1"), "")
        self.assertEqual([p["title"] for p in posts], ["Automatic Dart release failed: dart-v0.1.1"])
        self.assertEqual(git(self.repo, "status", "--porcelain"), "")

    def test_expect_head_mismatch_releases_nothing(self):
        self.change_table()
        rc, out, err = self.real_run(extra_args=("--expect-head", self.base))
        self.assertEqual(rc, 0)
        self.assertIn("the later ci run will release", out)
        self.assertEqual(git(self.origin, "rev-parse", "refs/heads/main"), self.base)

    def test_expect_head_match_releases(self):
        head = self.change_table()
        rc, out, err = self.real_run(extra_args=("--expect-head", head))
        self.assertEqual((rc, err), (0, None))
        self.assertEqual(git(self.origin, "tag", "--list", "dart-v0.1.1"), "dart-v0.1.1")



if __name__ == "__main__":
    unittest.main()
