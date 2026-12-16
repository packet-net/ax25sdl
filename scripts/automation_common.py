#!/usr/bin/env python3
"""Shared helpers for the spec/release automation scripts. Stdlib only."""
import contextlib
import json
import os
import subprocess
import tempfile
import urllib.error
import urllib.parse
import urllib.request


class AutomationError(RuntimeError):
    pass


TOKEN_ENV_VARS = ("GH_TOKEN", "GITHUB_TOKEN")


def scrubbed_env():
    """The process environment without the App token, for subprocesses that need no credentials."""
    return {k: v for k, v in os.environ.items() if k not in TOKEN_ENV_VARS}


def run(cmd, cwd=None, check=True, capture=True, env=None):
    """Run a command. The token variables are removed from its environment unless env is given."""
    if env is None:
        env = scrubbed_env()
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

    def get_paged_key(self, path, key):
        """Collect a paginated endpoint that wraps its items as {"total_count": n, key: [...]}."""
        page = 1
        items = []
        while True:
            sep = "&" if "?" in path else "?"
            data = self.request("GET", f"{path}{sep}per_page=100&page={page}")
            if not isinstance(data, dict) or not isinstance(data.get(key), list):
                raise AutomationError(f"GitHub API GET {path} did not return an object with '{key}'")
            page_items = data[key]
            items.extend(page_items)
            total = data.get("total_count")
            if not isinstance(total, int):
                raise AutomationError(f"GitHub API GET {path} returned no total_count")
            if len(items) >= total:
                return items
            if not page_items:
                raise AutomationError(f"GitHub API GET {path} returned {len(items)} of {total} items")
            page += 1


def app_bot_login(app_slug=None, slug_only=False):
    """Login of the App's bot account, as it appears as the author of PRs the App opens.

    With slug_only the login comes from the App slug alone, never from BOT_NAME or GIT_AUTHOR_NAME.
    """
    if not slug_only:
        name = os.environ.get("BOT_NAME") or os.environ.get("GIT_AUTHOR_NAME")
        if name:
            return name
    slug = app_slug or os.environ.get("APP_SLUG")
    if not slug:
        raise AutomationError("APP_SLUG must be set to know the App bot login" if slug_only
                              else "APP_SLUG (or BOT_NAME) must be set to know the App bot login")
    return slug + "[bot]"


def find_issue_by_title(api, slug, title, state="all"):
    for issue in api.get_list(f"/repos/{slug}/issues?state={state}"):
        if issue.get("pull_request"):
            continue
        if issue.get("title") == title:
            return issue
    return None


def upsert_issue(api, slug, title, body, dry_run):
    existing = find_issue_by_title(api, slug, title)
    if existing:
        number = existing["number"]
        if dry_run:
            print(f"dry-run: would update issue #{number}: {title}")
            return
        api.request("PATCH", f"/repos/{slug}/issues/{number}",
                    {"title": title, "body": body, "state": "open"})
        print(f"updated issue #{number}: {title}")
    else:
        if dry_run:
            print(f"dry-run: would open issue: {title}")
            return
        created = api.request("POST", f"/repos/{slug}/issues", {"title": title, "body": body})
        print(f"opened issue #{created.get('number')}: {created.get('html_url', '')}")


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


@contextlib.contextmanager
def authed_remote(repo, token):
    """Yield (url, env) for talking to origin with the token, via a one-shot askpass helper.

    The token is only in the environment of the git command that is handed this env.
    """
    env = scrubbed_env()
    # The shared runner's global and system git config must not influence a command that carries the
    # token, nor decide where it is sent (url.*.insteadOf rewrites apply to the origin lookup too).
    env["GIT_CONFIG_GLOBAL"] = os.devnull
    env["GIT_CONFIG_NOSYSTEM"] = "1"
    origin = git_out(repo, "remote", "get-url", "origin", env=env)
    url = origin
    askpass = None
    if origin.startswith("https://") or origin.startswith("http://"):
        if not token:
            raise AutomationError("GH_TOKEN is required to talk to GitHub")
        scheme, rest = origin.split("://", 1)
        first, _, tail = rest.partition("/")
        if "@" in first:
            first = first.split("@", 1)[1]
        url = f"{scheme}://x-access-token@{first}/{tail}"
        fd, askpass = tempfile.mkstemp(prefix="git-askpass-")
        with os.fdopen(fd, "w", encoding="utf-8") as fh:
            fh.write("#!/bin/sh\nprintf '%s\\n' \"$GH_TOKEN\"\n")
        os.chmod(askpass, 0o700)
        env["GH_TOKEN"] = token
        env["GIT_ASKPASS"] = askpass
        env["GIT_TERMINAL_PROMPT"] = "0"
    try:
        yield url, env
    finally:
        if askpass:
            try:
                os.unlink(askpass)
            except OSError:
                pass


# Per-command settings for git calls that carry the token: no credential helpers (the askpass
# helper from authed_remote is the only credential source) and no workspace hooks.
TOKEN_GIT_FLAGS = ("-c", "credential.helper=", "-c", "core.hooksPath=" + os.devnull)


def token_git(repo, *args, env):
    return git_out(repo, *TOKEN_GIT_FLAGS, *args, env=env)


def remote_ref_sha(repo, ref, token):
    """The sha origin has for a full ref name, or None when it does not exist."""
    with authed_remote(repo, token) as (url, env):
        out = token_git(repo, "ls-remote", url, ref, env=env)
    for line in out.splitlines():
        sha, _, name = line.partition("\t")
        if name == ref:
            return sha
    return None


def fetch_with_token(repo, refspec, token):
    with authed_remote(repo, token) as (url, env):
        token_git(repo, "fetch", "--quiet", url, refspec, env=env)


def push_with_token(repo, refspecs, token, force_with_lease=None, atomic=False):
    """Push one refspec or a list of them to origin. A lease is 'ref:expected-sha'."""
    if isinstance(refspecs, str):
        refspecs = [refspecs]
    with authed_remote(repo, token) as (url, env):
        args = ["push"]
        if atomic:
            args.append("--atomic")
        if force_with_lease:
            args.append("--force-with-lease=" + force_with_lease)
        args.append(url)
        args.extend(refspecs)
        token_git(repo, *args, env=env)
