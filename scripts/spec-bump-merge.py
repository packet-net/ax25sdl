#!/usr/bin/env python3
"""Merge a green spec-bump PR, or record failing CI in one issue.

Usage: python3 scripts/spec-bump-merge.py [--dry-run] [--event-file PATH]

Reads a workflow_run event (GITHUB_EVENT_PATH by default). This runs in a
privileged context, so it only ever acts on this repository's own spec-bump
PRs: the run must be a pull_request run of .github/workflows/ci.yml from this
repository, the PR must come from a branch of this repository, be authored by
the release App's bot account, and (to merge) change only the ax25spec pin and
generated paths under spec/. A green run (every job success or skipped, none
missing) whose PR head still equals the run head SHA is squash-merged with the
GitHub App token, and that bump's failing-CI issue is closed. A failed run
leaves the PR open and creates or updates one issue naming the failing jobs.
"""
import argparse
import json
import os
import re
import sys

from automation_common import (
    AutomationError,
    GitHubAPI,
    app_bot_login,
    find_issue_by_title,
    repo_slug,
    upsert_issue,
)

CI_WORKFLOW_PATH = ".github/workflows/ci.yml"
SPEC_BUMP_PIN = "ax25spec"
# The files endpoint lists at most 3000 files.
MAX_LISTABLE_FILES = 3000
# Codegen writes only under these (see DefaultCsharpOut etc. in the codegen Program.cs).
SPEC_BUMP_PATH_PREFIXES = (
    "spec/c/",
    "spec/csharp/",
    "spec/dart/",
    "spec/go/",
    "spec/json/",
    "spec/python/",
    "spec/rust/",
    "spec/tla/",
    "spec/ts/",
)


def parse_args():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--dry-run", action="store_true",
                        help="read state and print the decision; do not merge or touch issues")
    parser.add_argument("--event-file", default=os.environ.get("GITHUB_EVENT_PATH"),
                        help="workflow_run event JSON (default: GITHUB_EVENT_PATH)")
    return parser.parse_args()


def short(sha):
    return (sha or "")[:7]


def load_event(path):
    if not path:
        raise AutomationError("no workflow_run event: GITHUB_EVENT_PATH or --event-file is required")
    with open(path, "r", encoding="utf-8") as fh:
        return json.load(fh)


def failed_jobs(jobs):
    failing = []
    for job in jobs:
        conclusion = (job.get("conclusion") or "").lower()
        if conclusion not in ("success", "skipped"):
            failing.append(job)
    return failing


def all_jobs_succeeded(run, jobs):
    if (run.get("conclusion") or "").lower() != "success":
        return False
    if failed_jobs(jobs):
        return False
    return any((job.get("conclusion") or "").lower() == "success" for job in jobs)


def find_pr(api, slug, branch):
    """The open PR whose head is this repository's branch, newest first. Forks never match."""
    pulls = api.get_list(f"/repos/{slug}/pulls?state=open")
    matches = []
    for pr in pulls:
        head = pr.get("head") or {}
        if head.get("ref") != branch:
            continue
        if (head.get("repo") or {}).get("full_name") != slug:
            continue
        matches.append(pr)
    matches.sort(key=lambda pr: pr.get("number", 0))
    return matches[-1] if matches else None


def identity_problems(run, pr, slug, bot_login):
    """Reasons this run and PR must not be acted on at all (empty when they are this repo's own bot PR)."""
    problems = []
    if run.get("event") != "pull_request":
        problems.append(f"run event is {run.get('event')!r}, not pull_request")
    if run.get("path") != CI_WORKFLOW_PATH:
        problems.append(f"run workflow path is {run.get('path')!r}, not {CI_WORKFLOW_PATH}")
    if (run.get("head_repository") or {}).get("full_name") != slug:
        problems.append("run head repository is not this repository")
    head = pr.get("head") or {}
    if (head.get("repo") or {}).get("full_name") != slug:
        problems.append("PR head repository is not this repository")
    if not (head.get("ref") or "").startswith("spec-bump/"):
        problems.append("PR head branch is not spec-bump/*")
    base = pr.get("base") or {}
    if base.get("ref") != "main" or (base.get("repo") or {}).get("full_name") != slug:
        problems.append("PR does not target main of this repository")
    if (pr.get("user") or {}).get("login") != bot_login:
        problems.append(f"PR author is not {bot_login}")
    return problems


def file_problems(pr, files):
    """Reasons the PR's file list is not a plain spec bump (empty when it is)."""
    problems = []
    if not files:
        return ["PR changes no files"]
    changed = pr.get("changed_files")
    if not isinstance(changed, int):
        problems.append("PR reports no changed_files count")
    elif changed != len(files):
        problems.append(f"PR reports {changed} changed files but {len(files)} were listed")
    elif changed >= MAX_LISTABLE_FILES:
        problems.append(f"PR changes {changed} files, too many for the file list to be complete")
    pinned = False
    for entry in files:
        for name in (entry.get("filename"), entry.get("previous_filename")):
            if name is None:
                continue
            if name == SPEC_BUMP_PIN:
                if entry.get("status") != "modified":
                    problems.append(f"{name} is {entry.get('status')}, not modified")
                else:
                    pinned = True
            elif not name.startswith(SPEC_BUMP_PATH_PREFIXES):
                problems.append(f"unexpected path {name}")
    if not pinned:
        problems.append("the ax25spec pin is not changed")
    return problems


def spec_sha_from_pr_or_branch(pr, branch):
    title = (pr or {}).get("title") or ""
    match = re.match(r"^Advance ax25spec to ([0-9a-fA-F]{7,40})\b", title)
    if match:
        return match.group(1)
    return branch.split("/", 1)[1] if "/" in branch else branch


def build_issue_body(run, pr, jobs):
    failing = failed_jobs(jobs)
    lines = []
    lines.append(f"CI failed for spec bump PR #{pr.get('number')} ({pr.get('html_url', '')}).")
    lines.append("")
    lines.append(f"Run: {run.get('html_url', '')}")
    lines.append("")
    if failing:
        lines.append("Failing jobs:")
        lines.append("")
        for job in failing:
            name = job.get("name") or "(unnamed job)"
            conclusion = job.get("conclusion") or "unknown"
            url = job.get("html_url") or ""
            lines.append(f"- {name} ({conclusion}) {url}".rstrip())
    else:
        lines.append("Failing jobs: none reported by the API.")
    lines.append("")
    return "\n".join(lines)


def close_failing_issue(api, slug, title, number, dry_run):
    issue = find_issue_by_title(api, slug, title, state="open")
    if not issue:
        return
    if dry_run:
        print(f"dry-run: would close issue #{issue['number']}: {title}")
        return
    api.request("POST", f"/repos/{slug}/issues/{issue['number']}/comments",
                {"body": f"Fixed: PR #{number} was merged after a green CI run."})
    api.request("PATCH", f"/repos/{slug}/issues/{issue['number']}", {"state": "closed"})
    print(f"closed issue #{issue['number']}: {title}")


def main():
    args = parse_args()
    dry_run = args.dry_run
    event = load_event(args.event_file)
    run = event.get("workflow_run") or {}
    branch = run.get("head_branch") or ""
    if not branch.startswith("spec-bump/"):
        print(f"not a spec-bump branch ({branch or 'none'}); nothing to do")
        return 0
    if (run.get("status") or "completed").lower() != "completed":
        print(f"ci run {run.get('id')} is not completed; nothing to do")
        return 0

    token = os.environ.get("GH_TOKEN") or os.environ.get("GITHUB_TOKEN")
    if not dry_run and not token:
        raise AutomationError("GH_TOKEN is required unless --dry-run is given")
    slug = repo_slug(event)
    api = GitHubAPI(token)
    bot_login = app_bot_login(slug_only=True)

    listed_pr = find_pr(api, slug, branch)
    if not listed_pr:
        print(f"no open pull request for {branch} from this repository; nothing to do")
        return 0
    # The list endpoint has neither changed_files nor a reliably fresh head; the single-PR one has both.
    pr = api.request("GET", f"/repos/{slug}/pulls/{listed_pr.get('number')}")
    if not isinstance(pr, dict):
        raise AutomationError(f"GitHub API returned no pull request #{listed_pr.get('number')}")
    problems = identity_problems(run, pr, slug, bot_login)
    if problems:
        print(f"refusing to act on run {run.get('id')} and PR #{pr.get('number')}: " + "; ".join(problems))
        return 0

    run_id = run.get("id")
    jobs = api.get_paged_key(f"/repos/{slug}/actions/runs/{run_id}/jobs?filter=latest", "jobs")
    run_head = run.get("head_sha") or ""
    pr_head = (pr.get("head") or {}).get("sha") or ""
    number = pr.get("number")

    if pr_head != run_head:
        print(f"PR #{number} head {short(pr_head)} differs from run head {short(run_head)}; ignoring this run")
        return 0

    conclusion = (run.get("conclusion") or "").lower()
    if conclusion == "success" and all_jobs_succeeded(run, jobs):
        files = api.get_list(f"/repos/{slug}/pulls/{number}/files")
        problems = file_problems(pr, files)
        if problems:
            print(f"refusing to merge PR #{number}: " + "; ".join(problems))
            return 0
        if dry_run:
            print(f"dry-run: would squash-merge PR #{number} at {short(run_head)}: {pr.get('html_url', '')}")
            return 0
        result = api.request("PUT", f"/repos/{slug}/pulls/{number}/merge", {
            "merge_method": "squash",
            "sha": run_head,
        })
        if not isinstance(result, dict) or not result.get("merged"):
            message = (result or {}).get("message", "no message") if isinstance(result, dict) else "no response"
            raise AutomationError(f"merge of PR #{number} failed: {message}")
        print(f"merged PR #{number} as {short(result.get('sha'))}: {pr.get('html_url', '')}")
        close_failing_issue(api, slug, f"Spec bump {spec_sha_from_pr_or_branch(pr, branch)} failing CI",
                            number, dry_run)
        return 0

    if conclusion in ("failure", "timed_out", "action_required", "startup_failure") or (
            conclusion == "success" and failed_jobs(jobs)):
        sha = spec_sha_from_pr_or_branch(pr, branch)
        title = f"Spec bump {sha} failing CI"
        body = build_issue_body(run, pr, jobs)
        upsert_issue(api, slug, title, body, dry_run)
        return 0

    print(f"ci run {run_id} conclusion is {conclusion or 'unknown'}; leaving PR #{number} open")
    return 0


if __name__ == "__main__":
    try:
        sys.exit(main())
    except AutomationError as exc:
        print(f"error: {exc}", file=sys.stderr)
        sys.exit(1)
