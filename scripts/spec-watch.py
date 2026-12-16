#!/usr/bin/env python3
"""Watch packethacking/ax25spec main and prepare a spec-bump pull request.

Usage: python3 scripts/spec-watch.py [--dry-run] [--repo PATH]

Environment for real runs: GH_TOKEN (GitHub App installation token),
GITHUB_REPOSITORY, APP_SLUG (or BOT_NAME and BOT_EMAIL).
A dry run regenerates in a temporary clone and performs no push, PR or tag.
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
    git,
    git_out,
    push_with_token,
    repo_slug_or_origin,
    run,
)


def parse_args():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--dry-run", action="store_true",
                        help="detect and regenerate only; do not push or open/update a PR")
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


def find_open_spec_bump_prs(api, slug):
    pulls = api.get_list(f"/repos/{slug}/pulls?state=open")
    matches = []
    for pr in pulls:
        head = pr.get("head") or {}
        ref = head.get("ref") or ""
        head_repo = (head.get("repo") or {}).get("full_name")
        if ref.startswith("spec-bump/") and (head_repo is None or head_repo == slug):
            matches.append(pr)
    matches.sort(key=lambda pr: pr.get("number", 0))
    return matches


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
            raise AutomationError("working tree has local changes; refusing to prepare a spec bump")
    sub = os.path.join(ws, "ax25spec")
    if not dry_run:
        sub_status = git_out(sub, "status", "--porcelain")
        if sub_status:
            raise AutomationError("ax25spec submodule has local changes; refusing to prepare a spec bump")
    git(sub, "checkout", "--quiet", "--detach", target)
    print(f"regenerating every backend from ax25spec {short(target)}")
    run(["dotnet", "run", "--project", "codegen/src/Packet.Sdl.CodeGen"], cwd=ws)
    git(ws, "update-index", "--add", "--cacheinfo", "160000", target, "ax25spec")
    git(ws, "add", "-A", "--", ".", ":(exclude)ax25spec")
    if git(ws, "diff", "--cached", "--quiet", check=False).returncode == 0:
        return []
    staged = git_out(ws, "diff", "--cached", "--name-only").splitlines()
    return [path for path in staged if path != "ax25spec"]


def main():
    args = parse_args()
    repo = os.path.abspath(args.repo)
    dry_run = args.dry_run
    token = os.environ.get("GH_TOKEN")
    if not dry_run and not token:
        raise AutomationError("GH_TOKEN is required unless --dry-run is given")

    sub = os.path.join(repo, "ax25spec")
    if not os.path.isdir(sub):
        raise AutomationError("ax25spec submodule is not present; run git submodule update --init")
    pinned = git_out(sub, "rev-parse", "HEAD")
    target = fetch_upstream(sub)

    if target == pinned:
        print(f"ax25spec main is up to date at {short(pinned)}; nothing to do")
        return 0
    if git(sub, "merge-base", "--is-ancestor", pinned, target, check=False).returncode != 0:
        if git(sub, "merge-base", "--is-ancestor", target, pinned, check=False).returncode == 0:
            print(f"ax25spec main {short(target)} is behind the pinned submodule {short(pinned)}; nothing to do")
            return 0
        raise AutomationError(
            f"ax25spec main {short(target)} has diverged from the pinned submodule {short(pinned)}")

    commit_lines = git_out(
        sub, "log", "--reverse", "--format=%h %s", f"{pinned}..{target}").splitlines()
    if not commit_lines:
        commit_lines = [short(target)]
    branch = "spec-bump/" + short(target)
    title = f"Advance ax25spec to {target}"

    api = GitHubAPI(token) if (token or not dry_run) else None
    slug = repo_slug_or_origin(repo) if api is not None else None
    existing_pr = None
    if api is not None:
        existing_pr = pick_existing_pr(find_open_spec_bump_prs(api, slug), branch)
    elif dry_run:
        print("dry-run: no GH_TOKEN; assuming no open spec-bump PR")

    work_branch = existing_pr["head"]["ref"] if existing_pr else branch

    cleanup_dir = None
    if dry_run:
        cleanup_dir, ws = make_dry_run_workspace(repo, pinned)
    else:
        ws = repo
        git(ws, "checkout", "-B", work_branch)

    try:
        regenerated_files = prepare_changes(ws, pinned, target, dry_run)
        body = build_pr_body(pinned, target, commit_lines, regenerated_files)

        if dry_run:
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
            return 0

        if not regenerated_files:
            if git(ws, "diff", "--cached", "--quiet", check=False).returncode == 0:
                print("ax25spec pin is already at the target and regeneration changed nothing; nothing to do")
                return 0
        staged_names = git_out(ws, "diff", "--cached", "--name-only").splitlines()
        if not staged_names:
            print("nothing staged; nothing to do")
            return 0

        name, email = app_bot_identity(api, os.environ.get("APP_SLUG"))
        commit_message = (
            f"Advance ax25spec to {target}\n\n"
            + "ax25spec commits:\n"
            + "".join(f"- {line}\n" for line in commit_lines)
        )
        git(ws, "-c", f"user.name={name}", "-c", f"user.email={email}",
            "-c", "commit.gpgsign=false", "commit", "-q", "-m", commit_message)
        head_sha = git_out(ws, "rev-parse", "HEAD")

        if existing_pr:
            number = existing_pr["number"]
            old_sha = (existing_pr.get("head") or {}).get("sha")
            tree = git_out(ws, "rev-parse", "HEAD^{tree}")
            same_tree = False
            if old_sha:
                old_commit = api.request("GET", f"/repos/{slug}/git/commits/{old_sha}")
                same_tree = ((old_commit or {}).get("tree") or {}).get("sha") == tree
            if same_tree:
                api.request("PATCH", f"/repos/{slug}/pulls/{number}", {"title": title, "body": body})
                print(f"PR #{number} is already up to date at {short(old_sha or head_sha)}; updated title and body")
                return 0
            lease = f"refs/heads/{work_branch}:{old_sha}" if old_sha else None
            push_with_token(ws, f"HEAD:refs/heads/{work_branch}", token, force_with_lease=lease)
            api.request("PATCH", f"/repos/{slug}/pulls/{number}", {"title": title, "body": body})
            url = existing_pr.get("html_url") or f"https://github.com/{slug}/pull/{number}"
            print(f"updated PR #{number}: {url} at {short(head_sha)}")
        else:
            push_with_token(ws, f"HEAD:refs/heads/{work_branch}", token)
            created = api.request("POST", f"/repos/{slug}/pulls", {
                "title": title,
                "head": work_branch,
                "base": "main",
                "body": body,
            })
            url = (created or {}).get("html_url") or ""
            print(f"opened PR: {url} at {short(head_sha)}")
        return 0
    finally:
        if cleanup_dir:
            shutil.rmtree(cleanup_dir, ignore_errors=True)


if __name__ == "__main__":
    try:
        sys.exit(main())
    except AutomationError as exc:
        print(f"error: {exc}", file=sys.stderr)
        sys.exit(1)
