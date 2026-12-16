#!/usr/bin/env python3
"""Merge a green spec-bump PR, or record failing CI in one issue.

Usage: python3 scripts/spec-bump-merge.py [--dry-run] [--event-file PATH]

Reads a workflow_run event (GITHUB_EVENT_PATH by default). Only runs for
branches starting with spec-bump/. A green run whose PR head still equals the
run head SHA is squash-merged with the GitHub App token. A failed run leaves
the PR open and creates or updates one issue naming the failing jobs and run.
"""
import argparse
import json
import os
import re
import sys

from automation_common import AutomationError, GitHubAPI, repo_slug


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
    pulls = api.get_list(f"/repos/{slug}/pulls?state=open")
    matches = []
    for pr in pulls:
        head = pr.get("head") or {}
        if head.get("ref") != branch:
            continue
        head_repo = (head.get("repo") or {}).get("full_name")
        if head_repo is not None and head_repo != slug:
            continue
        matches.append(pr)
    matches.sort(key=lambda pr: pr.get("number", 0))
    return matches[-1] if matches else None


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


def find_issue_by_title(api, slug, title):
    issues = api.get_list(f"/repos/{slug}/issues?state=all")
    for issue in issues:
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

    pr = find_pr(api, slug, branch)
    if not pr:
        print(f"no open pull request for {branch}; nothing to do")
        return 0

    run_id = run.get("id")
    jobs = api.get_list(f"/repos/{slug}/actions/runs/{run_id}/jobs")
    run_head = run.get("head_sha") or ""
    pr_head = (pr.get("head") or {}).get("sha") or ""
    number = pr.get("number")

    if pr_head != run_head:
        print(f"PR #{number} head {short(pr_head)} differs from run head {short(run_head)}; ignoring this run")
        return 0

    conclusion = (run.get("conclusion") or "").lower()
    if conclusion == "success" and all_jobs_succeeded(run, jobs):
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
