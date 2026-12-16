#!/usr/bin/env python3
"""Watch packethacking/ax25spec main and prepare a spec-bump pull request.

Usage: python3 scripts/spec-watch.py [--dry-run] [--phase prepare|publish|all] [--repo PATH]

Phases: prepare fetches ax25spec, advances the pin and regenerates every backend,
leaving the result staged, with no token anywhere; publish commits the staged
bump and pushes the spec-bump branch and opens or updates the PR, which needs
GH_TOKEN (GitHub App installation token), GITHUB_REPOSITORY and APP_SLUG (or
BOT_NAME and BOT_EMAIL). The workflow mints the token only for publish. The
default, all, does both. A dry run regenerates in a temporary clone and
performs no push, PR or tag.

The App needs Contents, Issues and Pull requests read/write.
"""
import argparse
import os
import shutil
import sys
import tempfile
from pathlib import Path

from automation_common import (
    AutomationError,
    GitHubAPI,
    app_bot_identity,
    app_bot_login,
    git,
    git_out,
    push_with_token,
    remote_ref_sha,
    repo_slug_or_origin,
    run,
)


def parse_args():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--dry-run", action="store_true",
                        help="detect and regenerate only; do not push or open/update a PR")
    parser.add_argument("--phase", choices=("prepare", "publish", "all"), default="all",
                        help="prepare: regenerate and stage, no token; publish: commit, push, PR; "
                             "all: both (default)")
    parser.add_argument("--repo", default=os.getcwd(),
                        help="repository checkout to operate in (default: current directory)")
    return parser.parse_args()


def short(sha, length=7):
    return sha[:length]


def fetch_upstream(sub):
    if git_out(sub, "rev-parse", "--is-shallow-repository") == "true":
        git(sub, "fetch", "--quiet", "--unshallow", "origin")
    git(sub, "fetch", "--quiet", "origin", "main")
    return git_out(sub, "rev-parse", "FETCH_HEAD")


def make_dry_run_workspace(repo, pinned):
    base_tmp = tempfile.mkdtemp(prefix="spec-watch-dry-run-")
    ws = os.path.join(base_tmp, "repo")
    head = git_out(repo, "rev-parse", "HEAD")
    run(["git", "clone", "--quiet", "--shared", "--no-checkout", str(repo), ws])
    git(ws, "checkout", "--quiet", "--detach", head)
    sub_dst = os.path.join(ws, "ax25spec")
    if os.path.exists(sub_dst):
        if os.path.isdir(sub_dst) and not os.listdir(sub_dst):
            os.rmdir(sub_dst)
        else:
            shutil.rmtree(sub_dst)
    source_sub = os.path.join(str(repo), "ax25spec")
    sub_gitdir = git_out(source_sub, "rev-parse", "--absolute-git-dir")
    run(["git", "clone", "--quiet", "--shared", "--no-checkout", sub_gitdir, sub_dst])
    origin_url = git_out(source_sub, "remote", "get-url", "origin")
    git(sub_dst, "remote", "set-url", "origin", origin_url)
    git(sub_dst, "checkout", "--quiet", "--detach", pinned)
    return base_tmp, ws


def find_open_spec_bump_prs(api, slug, bot_login):
    """Open spec-bump PRs from this repository: (authored by the bot, authored by anyone else)."""
    pulls = api.get_list(f"/repos/{slug}/pulls?state=open")
    mine = []
    foreign = []
    for pr in pulls:
        head = pr.get("head") or {}
        ref = head.get("ref") or ""
        if not ref.startswith("spec-bump/"):
            continue
        if (head.get("repo") or {}).get("full_name") != slug:
            continue
        if (pr.get("user") or {}).get("login") == bot_login:
            mine.append(pr)
        else:
            foreign.append(pr)
    mine.sort(key=lambda pr: pr.get("number", 0))
    return mine, foreign


def rejected_closed_pr(api, slug, branch):
    """A PR for this branch that was closed without merging (a human turned the bump down), or None."""
    owner = slug.split("/", 1)[0]
    closed = api.get_list(f"/repos/{slug}/pulls?state=closed&head={owner}:{branch}")
    for pr in closed:
        head = pr.get("head") or {}
        if head.get("ref") == branch and (head.get("repo") or {}).get("full_name") == slug \
                and not pr.get("merged_at"):
            return pr
    return None


def pick_existing_pr(matches, branch):
    if not matches:
        return None
    exact = [pr for pr in matches if (pr.get("head") or {}).get("ref") == branch]
    if exact:
        return exact[-1]
    return matches[-1]


def build_pr_body(pinned, target, commits, regenerated_files):
    lines = [f"Advance ax25spec to {target}.", ""]
    lines.append(f"ax25spec commits since {short(pinned)} ({short(pinned)}..{short(target)}):")
    lines.append("")
    for commit_line in commits:
        lines.append(f"- {commit_line}")
    lines.append("")
    if regenerated_files:
        lines.append("Regenerated files:")
        lines.append("")
        for path in regenerated_files:
            lines.append(f"- `{path}`")
    else:
        lines.append("Regenerated files: none (no generated backend changed).")
    lines.append("")
    return "\n".join(lines)


def prepare_changes(ws, pinned, target, dry_run):
    if not dry_run:
        status = git_out(ws, "status", "--porcelain")
        if status:
            raise AutomationError("working tree has local changes; refusing to prepare a spec bump: " + "; ".join(status.splitlines()[:10]))
    sub = os.path.join(ws, "ax25spec")
    if not dry_run:
        sub_status = git_out(sub, "status", "--porcelain")
        if sub_status:
            raise AutomationError("ax25spec submodule has local changes; refusing to prepare a spec bump: " + "; ".join(sub_status.splitlines()[:10]))
    git(sub, "checkout", "--quiet", "--detach", target)
    print(f"regenerating every backend from ax25spec {short(target)}")
    run(["dotnet", "run", "--project", "codegen/src/Packet.Sdl.CodeGen"], cwd=ws)
    git(ws, "update-index", "--add", "--cacheinfo", "160000", target, "ax25spec")
    git(ws, "add", "-A", "--", ".", ":(exclude)ax25spec")
    if git(ws, "diff", "--cached", "--quiet", check=False).returncode == 0:
        return []
    staged = git_out(ws, "diff", "--cached", "--name-only").splitlines()
    return [path for path in staged if path != "ax25spec"]


def gitlink_sha(repo, staged):
    """The sha the superproject records for ax25spec: in HEAD, or in the index when staged."""
    if staged:
        out = git_out(repo, "ls-files", "--stage", "--", "ax25spec")
    else:
        out = git_out(repo, "ls-tree", "HEAD", "--", "ax25spec")
    parts = out.split()
    if staged:
        if len(parts) < 2 or parts[0] != "160000":
            raise AutomationError("the index has no ax25spec gitlink")
        return parts[1]
    if len(parts) < 3 or parts[0] != "160000":
        raise AutomationError("HEAD has no ax25spec gitlink")
    return parts[2]


def detect(repo):
    """Compare ax25spec main with the pin. Returns (pinned, target) when a bump is due, else None."""
    sub = os.path.join(repo, "ax25spec")
    if not os.path.isdir(sub):
        raise AutomationError("ax25spec submodule is not present; run git submodule update --init")
    pinned = git_out(sub, "rev-parse", "HEAD")
    target = fetch_upstream(sub)
    if target == pinned:
        print(f"ax25spec main is up to date at {short(pinned)}; nothing to do")
        return None
    if git(sub, "merge-base", "--is-ancestor", pinned, target, check=False).returncode != 0:
        if git(sub, "merge-base", "--is-ancestor", target, pinned, check=False).returncode == 0:
            print(f"ax25spec main {short(target)} is behind the pinned submodule {short(pinned)}; nothing to do")
            return None
        raise AutomationError(
            f"ax25spec main {short(target)} has diverged from the pinned submodule {short(pinned)}")
    return pinned, target


def commits_between(repo, pinned, target):
    sub = os.path.join(repo, "ax25spec")
    lines = git_out(sub, "log", "--reverse", "--format=%h %s", f"{pinned}..{target}").splitlines()
    return lines or [short(target)]


def print_dry_run(existing_pr, work_branch, api, title, body, regenerated_files):
    if existing_pr:
        print(f"dry-run: would update PR #{existing_pr['number']} on branch {work_branch}")
    else:
        print(f"dry-run: would create branch {work_branch}"
              + (" (or update an existing open spec-bump PR)" if api is None else ""))
    print(f"title: {title}")
    print("pr body:")
    for line in body.splitlines():
        print("  " + line)
    if regenerated_files:
        print("regenerated files:")
        for path in regenerated_files:
            print(f"  {path}")
    else:
        print("regenerated files: none")
    print("dry-run: no branch pushed, no PR opened, no tag created")


def publish(repo, token, pinned, target, regenerated_files):
    """Commit the staged bump and push it, opening or updating the one spec-bump PR."""
    if not token:
        raise AutomationError("GH_TOKEN is required to publish a spec bump")
    api = GitHubAPI(token)
    slug = repo_slug_or_origin(repo)
    name, email = app_bot_identity(api, os.environ.get("APP_SLUG"))
    branch = "spec-bump/" + short(target)
    title = f"Advance ax25spec to {target}"

    mine, foreign = find_open_spec_bump_prs(api, slug, name)
    for pr in foreign:
        if (pr.get("head") or {}).get("ref") == branch:
            raise AutomationError(
                f"PR #{pr.get('number')} on {branch} is not authored by {name}; refusing to touch it")
    existing_pr = pick_existing_pr(mine, branch)
    if existing_pr is None:
        rejected = rejected_closed_pr(api, slug, branch)
        if rejected:
            print(f"PR #{rejected.get('number')} for {branch} was closed without merging; "
                  "not reopening it")
            return 0
    work_branch = existing_pr["head"]["ref"] if existing_pr else branch

    commit_lines = commits_between(repo, pinned, target)
    body = build_pr_body(pinned, target, commit_lines, regenerated_files)
    git(repo, "checkout", "-q", "-B", work_branch)
    commit_message = (
        f"Advance ax25spec to {target}\n\n"
        + "ax25spec commits:\n"
        + "".join(f"- {line}\n" for line in commit_lines)
    )
    git(repo, "-c", f"user.name={name}", "-c", f"user.email={email}",
        "-c", "commit.gpgsign=false", "commit", "-q", "-m", commit_message)
    head_sha = git_out(repo, "rev-parse", "HEAD")

    if existing_pr:
        number = existing_pr["number"]
        old_sha = (existing_pr.get("head") or {}).get("sha")
        tree = git_out(repo, "rev-parse", "HEAD^{tree}")
        same_tree = False
        if old_sha:
            old_commit = api.request("GET", f"/repos/{slug}/git/commits/{old_sha}")
            same_tree = ((old_commit or {}).get("tree") or {}).get("sha") == tree
        if same_tree:
            api.request("PATCH", f"/repos/{slug}/pulls/{number}", {"title": title, "body": body})
            print(f"PR #{number} is already up to date at {short(old_sha or head_sha)}; updated title and body")
            return 0
        lease = f"refs/heads/{work_branch}:{old_sha}" if old_sha else None
        push_with_token(repo, f"HEAD:refs/heads/{work_branch}", token, force_with_lease=lease)
        api.request("PATCH", f"/repos/{slug}/pulls/{number}", {"title": title, "body": body})
        url = existing_pr.get("html_url") or f"https://github.com/{slug}/pull/{number}"
        print(f"updated PR #{number}: {url} at {short(head_sha)}")
    else:
        # A leftover branch without a PR is replaced only if it is still what we saw.
        leftover = remote_ref_sha(repo, f"refs/heads/{work_branch}", token)
        lease = f"refs/heads/{work_branch}:{leftover}" if leftover else None
        push_with_token(repo, f"HEAD:refs/heads/{work_branch}", token, force_with_lease=lease)
        created = api.request("POST", f"/repos/{slug}/pulls", {
            "title": title,
            "head": work_branch,
            "base": "main",
            "body": body,
        })
        print(f"opened PR: {(created or {}).get('html_url') or ''} at {short(head_sha)}")
    return 0


def main():
    args = parse_args()
    repo = os.path.abspath(args.repo)
    dry_run = args.dry_run
    phase = args.phase
    if dry_run and phase != "all":
        raise AutomationError("--dry-run does not combine with --phase")
    token = os.environ.get("GH_TOKEN")
    if phase in ("publish", "all") and not dry_run and not token:
        raise AutomationError("GH_TOKEN is required unless --dry-run is given or the phase is prepare")
    if phase == "prepare" and token:
        raise AutomationError("GH_TOKEN must not be set for the prepare phase")

    regenerated_files = []
    if phase in ("prepare", "all"):
        due = detect(repo)
        if due is None:
            return 0
        pinned, target = due
        if dry_run:
            return dry_run_report(repo, pinned, target, token)
        regenerated_files = prepare_changes(repo, pinned, target, False)
        if phase == "prepare":
            print(f"prepared the bump to {short(target)}; {len(regenerated_files)} generated file(s) staged")
            return 0
    # publish: the staged state is the contract between the phases
    pinned = gitlink_sha(repo, staged=False)
    target = gitlink_sha(repo, staged=True)
    if pinned == target:
        print("no ax25spec bump is staged; nothing to do")
        return 0
    if not regenerated_files:
        staged = git_out(repo, "diff", "--cached", "--name-only").splitlines()
        regenerated_files = [path for path in staged if path != "ax25spec"]
    return publish(repo, token, pinned, target, regenerated_files)


def dry_run_report(repo, pinned, target, token):
    branch = "spec-bump/" + short(target)
    title = f"Advance ax25spec to {target}"
    commit_lines = commits_between(repo, pinned, target)
    api = GitHubAPI(token) if token else None
    existing_pr = None
    if api is not None:
        slug = repo_slug_or_origin(repo)
        name = app_bot_login()
        mine, _foreign = find_open_spec_bump_prs(api, slug, name)
        existing_pr = pick_existing_pr(mine, branch)
    else:
        print("dry-run: no GH_TOKEN; assuming no open spec-bump PR")
    work_branch = existing_pr["head"]["ref"] if existing_pr else branch
    cleanup_dir, ws = make_dry_run_workspace(repo, pinned)
    try:
        regenerated_files = prepare_changes(ws, pinned, target, True)
        body = build_pr_body(pinned, target, commit_lines, regenerated_files)
        print_dry_run(existing_pr, work_branch, api, title, body, regenerated_files)
        return 0
    finally:
        shutil.rmtree(cleanup_dir, ignore_errors=True)


if __name__ == "__main__":
    try:
        sys.exit(main())
    except AutomationError as exc:
        print(f"error: {exc}", file=sys.stderr)
        sys.exit(1)
