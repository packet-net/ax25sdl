#!/usr/bin/env python3
"""Shared helpers for the spec/release automation scripts. Stdlib only."""
import json
import os
import subprocess
import tempfile
import urllib.error
import urllib.parse
import urllib.request


class AutomationError(RuntimeError):
    pass


def run(cmd, cwd=None, check=True, capture=True, env=None):
    proc = subprocess.run(
        cmd,
        cwd=cwd,
        env=env,
        text=True,
        capture_output=capture,
    )
    if check and proc.returncode != 0:
        stderr = (proc.stderr or "").strip()
        stdout = (proc.stdout or "").strip()
        detail = stderr or stdout
        raise AutomationError(f"command failed ({proc.returncode}): {' '.join(cmd)}: {detail}")
    return proc


def git(repo, *args, check=True, env=None):
    return run(["git", "-C", str(repo), *args], check=check, env=env)


def git_out(repo, *args, env=None):
    return git(repo, *args, env=env).stdout.strip()


def repo_slug(event=None):
    slug = os.environ.get("GITHUB_REPOSITORY")
    if not slug and event:
        slug = (event.get("repository") or {}).get("full_name")
    if not slug:
        raise AutomationError("GITHUB_REPOSITORY is not set")
    return slug


def repo_slug_or_origin(repo):
    slug = os.environ.get("GITHUB_REPOSITORY")
    if slug:
        return slug
    origin = git_out(repo, "remote", "get-url", "origin")
    if origin.startswith("git@github.com:"):
        rest = origin[len("git@github.com:"):]
    elif origin.startswith("https://github.com/"):
        rest = origin[len("https://github.com/"):]
    else:
        raise AutomationError("GITHUB_REPOSITORY is not set and origin is not a GitHub URL")
    if rest.endswith(".git"):
        rest = rest[:-4]
    if rest.count("/") != 1:
        raise AutomationError("cannot derive owner/repo from origin URL")
    return rest


class GitHubAPI:
    def __init__(self, token=None, api_url=None):
        self.token = token
        self.api_url = (api_url or os.environ.get("GITHUB_API_URL") or "https://api.github.com").rstrip("/")

    def request(self, method, path, data=None):
        url = path if path.startswith("http://") or path.startswith("https://") else self.api_url + path
        body = None
        if data is not None:
            body = json.dumps(data).encode("utf-8")
        req = urllib.request.Request(url, data=body, method=method)
        req.add_header("Accept", "application/vnd.github+json")
        req.add_header("User-Agent", "ax25sdl-automation")
        if body is not None:
            req.add_header("Content-Type", "application/json")
        if self.token:
            req.add_header("Authorization", "Bearer " + self.token)
        try:
            with urllib.request.urlopen(req, timeout=60) as resp:
                raw = resp.read().decode("utf-8")
                if not raw:
                    return None
                content_type = resp.headers.get("Content-Type", "")
                if "json" in content_type or raw[:1] in "[{":
                    return json.loads(raw)
                return raw
        except urllib.error.HTTPError as exc:
            try:
                raw = exc.read().decode("utf-8", errors="replace")
            finally:
                exc.close()
            message = raw
            try:
                message = json.loads(raw).get("message", raw)
            except ValueError:
                pass
            raise AutomationError(f"GitHub API {method} {path} failed ({exc.code}): {message}") from None
        except urllib.error.URLError as exc:
            raise AutomationError(f"GitHub API {method} {path} failed: {exc.reason}") from None

    def get_list(self, path):
        page = 1
        items = []
        while True:
            sep = "&" if "?" in path else "?"
            page_items = self.request("GET", f"{path}{sep}per_page=100&page={page}")
            if not isinstance(page_items, list):
                raise AutomationError(f"GitHub API GET {path} did not return a list")
            items.extend(page_items)
            if len(page_items) < 100:
                return items
            page += 1


def app_bot_identity(api=None, app_slug=None):
    name = os.environ.get("BOT_NAME") or os.environ.get("GIT_AUTHOR_NAME")
    email = os.environ.get("BOT_EMAIL") or os.environ.get("GIT_AUTHOR_EMAIL")
    if name and email:
        return name, email
    slug = app_slug or os.environ.get("APP_SLUG")
    if not slug:
        raise AutomationError("APP_SLUG (or BOT_NAME and BOT_EMAIL) must be set for the App bot identity")
    public = GitHubAPI(token=None, api_url=api.api_url if api is not None else None)
    quoted = urllib.parse.quote(slug + "[bot]", safe="")
    user = public.request("GET", "/users/" + quoted)
    if not isinstance(user, dict) or not user.get("id"):
        raise AutomationError(f"cannot resolve the GitHub App bot user for slug '{slug}'")
    login = user.get("login") or slug + "[bot]"
    return login, f"{user['id']}+{login}@users.noreply.github.com"


def push_with_token(repo, refspec, token, force_with_lease=None):
    origin = git_out(repo, "remote", "get-url", "origin")
    url = origin
    if origin.startswith("https://") or origin.startswith("http://"):
        scheme, rest = origin.split("://", 1)
        first, _, tail = rest.partition("/")
        if "@" in first:
            first = first.split("@", 1)[1]
        url = f"{scheme}://x-access-token@{first}/{tail}"
        if not token:
            raise AutomationError("GH_TOKEN is required to push to GitHub")
    args = ["push"]
    if force_with_lease:
        args.append("--force-with-lease=" + force_with_lease)
    args.extend([url, refspec])
    env = os.environ.copy()
    askpass = None
    if url.startswith("http://") or url.startswith("https://"):
        fd, askpass = tempfile.mkstemp(prefix="git-askpass-")
        with os.fdopen(fd, "w", encoding="utf-8") as fh:
            fh.write("#!/bin/sh\nprintf '%s\\n' \"$GH_TOKEN\"\n")
        os.chmod(askpass, 0o700)
        env["GH_TOKEN"] = token or ""
        env["GIT_ASKPASS"] = askpass
        env["GIT_TERMINAL_PROMPT"] = "0"
    try:
        git(repo, *args, env=env)
    finally:
        if askpass:
            try:
                os.unlink(askpass)
            except OSError:
                pass
