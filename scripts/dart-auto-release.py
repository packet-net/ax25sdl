#!/usr/bin/env python3
"""Release spec/dart automatically when its generated lib changes on main.

Usage: python3 scripts/dart-auto-release.py [--dry-run] [--repo PATH]

Compares spec/dart/lib/ with the last dart-v* tag (or the 0.1.0 publish commit
1e95324 if there is no tag), bumps pubspec.yaml (minor when a generated
closed-set enum changed, otherwise patch), prepends a CHANGELOG entry naming
the ax25spec commit, commits to main as the GitHub App's bot identity, and
tags and pushes dart-v<version> so publish-pub.yml runs. A dry run changes
nothing locally and pushes no commit or tag.
"""
import argparse
import os
import re
import sys

from automation_common import (
    AutomationError,
    GitHubAPI,
    app_bot_identity,
    git,
    git_out,
    push_with_token,
)

BASE_COMMIT = "1e95324d7d6aeadad4b333400a51f7c9cfeafa3e"
INITIAL_TAG = "dart-v0.1.0"
CLOSED_SET_FILES = (
    "spec/dart/lib/src/ax25_action_verb.g.dart",
    "spec/dart/lib/src/ax25_guard.g.dart",
    "spec/dart/lib/src/ax25_event.g.dart",
)
DART_LIB = "spec/dart/lib"
PUBSPEC = "spec/dart/pubspec.yaml"
CHANGELOG = "spec/dart/CHANGELOG.md"


def parse_args():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--dry-run", action="store_true",
                        help="print what would change; write nothing, tag nothing, push nothing")
    parser.add_argument("--repo", default=os.getcwd(),
                        help="repository checkout to operate in (default: current directory)")
    return parser.parse_args()


def tag_key(tag):
    match = re.fullmatch(r"dart-v(\d+)\.(\d+)\.(\d+)", tag)
    if not match:
        return None
    return tuple(int(part) for part in match.groups())


def dart_tags(repo):
    raw = git_out(repo, "tag", "--list", "dart-v*")
    tags = [line.strip() for line in raw.splitlines() if tag_key(line.strip()) is not None]
    tags.sort(key=tag_key, reverse=True)
    return tags


def parse_version(text):
    match = re.search(r"(?m)^version:[ \t]*(\S+)[ \t]*$", text)
    if not match:
        raise AutomationError(f"{PUBSPEC} has no version line")
    version = match.group(1)
    if not re.fullmatch(r"\d+\.\d+\.\d+", version):
        raise AutomationError(f"{PUBSPEC} version '{version}' is not MAJOR.MINOR.PATCH")
    return version


def bump_version(version, kind):
    major, minor, patch = (int(part) for part in version.split("."))
    if kind == "minor":
        return f"{major}.{minor + 1}.0"
    return f"{major}.{minor}.{patch + 1}"


def ax25spec_commit(repo):
    line = git_out(repo, "ls-tree", "HEAD", "ax25spec")
    match = re.match(r"^160000 commit ([0-9a-f]{40})\tax25spec$", line)
    if not match:
        raise AutomationError("HEAD has no ax25spec submodule entry")
    return match.group(1)


def git_show(repo, path):
    return git(repo, "show", f"HEAD:{path}").stdout


def write_file(path, content):
    with open(path, "w", encoding="utf-8", newline="\n") as fh:
        fh.write(content)


def main():
    args = parse_args()
    repo = os.path.abspath(args.repo)
    dry_run = args.dry_run
    token = os.environ.get("GH_TOKEN")
    if not dry_run and not token:
        raise AutomationError("GH_TOKEN is required unless --dry-run is given")

    tags = dart_tags(repo)
    initial_missing = INITIAL_TAG not in tags
    if initial_missing:
        if git(repo, "cat-file", "-e", f"{BASE_COMMIT}^{{commit}}", check=False).returncode != 0:
            raise AutomationError(
                f"base commit {BASE_COMMIT} for {INITIAL_TAG} is not in this repository")

    if tags:
        base_tag = tags[0]
        base_commit = git_out(repo, "rev-list", "-n", "1", base_tag)
        base_label = base_tag
    else:
        base_commit = BASE_COMMIT
        base_label = f"the 0.1.0 publish commit {BASE_COMMIT[:7]}"

    diff = git(repo, "diff", "--quiet", base_commit, "HEAD", "--", DART_LIB, check=False)
    if diff.returncode not in (0, 1):
        raise AutomationError("git diff failed while comparing spec/dart/lib")
    pubspec = git_show(repo, PUBSPEC)
    version = parse_version(pubspec)

    if diff.returncode == 0:
        print(f"spec/dart/lib is unchanged since {base_label}; {version} is current, nothing to release")
        if initial_missing:
            if dry_run:
                print(f"dry-run: would tag {INITIAL_TAG} on {BASE_COMMIT[:7]} (0.1.0 publish commit)")
            else:
                git(repo, "tag", INITIAL_TAG, BASE_COMMIT)
                push_with_token(repo, f"refs/tags/{INITIAL_TAG}:refs/tags/{INITIAL_TAG}", token)
                print(f"tagged {INITIAL_TAG} on {BASE_COMMIT[:7]} (0.1.0 publish commit)")
        if dry_run:
            print("dry-run: no commit, tag or push")
        return 0

    changed_files = git_out(
        repo, "diff", "--name-only", base_commit, "HEAD", "--", DART_LIB).splitlines()
    closed_changed = sorted(set(changed_files) & set(CLOSED_SET_FILES))
    kind = "minor" if closed_changed else "patch"
    new_version = bump_version(version, kind)
    sha = ax25spec_commit(repo)
    reason = (
        "closed-set enums changed (" + ", ".join(os.path.basename(p) for p in closed_changed) + ")"
        if closed_changed else "generated tables changed"
    )

    print(f"spec/dart/lib changed since {base_label}: {len(changed_files)} file(s)")
    print(f"closed-set changes: {', '.join(os.path.basename(p) for p in closed_changed) or 'none'}")
    print(f"would cut {version} -> {new_version} ({kind}: {reason})")
    print(f"ax25spec commit: {sha}")

    changelog = git_show(repo, CHANGELOG)
    entry = f"- Tables regenerated from ax25spec {sha}"
    if closed_changed:
        entry += "; closed-set enums changed"
    entry += ".\n"
    new_changelog = f"## {new_version}\n\n{entry}\n" + changelog
    new_pubspec, substitutions = re.subn(
        r"(?m)^version:[ \t]*\S+[ \t]*$", f"version: {new_version}", pubspec, count=1)
    if substitutions != 1:
        raise AutomationError(f"could not update the version line in {PUBSPEC}")

    if dry_run:
        if initial_missing:
            print(f"dry-run: would tag {INITIAL_TAG} on {BASE_COMMIT[:7]} (0.1.0 publish commit)")
        print(f"dry-run: would set {PUBSPEC} version to {new_version}")
        print("dry-run: would prepend to CHANGELOG.md:")
        for line in new_changelog[: len(new_changelog) - len(changelog)].splitlines():
            print(f"  {line}")
        print(f"dry-run: would commit to main, tag dart-v{new_version} and push both")
        print("dry-run: no commit, tag or push")
        return 0

    api = GitHubAPI(token)
    name, email = app_bot_identity(api, os.environ.get("APP_SLUG"))

    if initial_missing:
        git(repo, "tag", INITIAL_TAG, BASE_COMMIT)
        push_with_token(repo, f"refs/tags/{INITIAL_TAG}:refs/tags/{INITIAL_TAG}", token)
        print(f"tagged {INITIAL_TAG} on {BASE_COMMIT[:7]} (0.1.0 publish commit)")

    write_file(os.path.join(repo, PUBSPEC), new_pubspec)
    write_file(os.path.join(repo, CHANGELOG), new_changelog)
    git(repo, "add", PUBSPEC, CHANGELOG)
    commit_message = (
        f"Release ax25sdl {new_version}\n\n"
        f"Regenerated from ax25spec {sha}; {kind} bump because {reason}.\n"
    )
    git(repo, "-c", f"user.name={name}", "-c", f"user.email={email}",
        "-c", "commit.gpgsign=false", "commit", "-q", "-m", commit_message)
    commit_sha = git_out(repo, "rev-parse", "HEAD")
    git(repo, "tag", f"dart-v{new_version}", commit_sha)
    push_with_token(repo, "HEAD:refs/heads/main", token)
    print(f"committed {commit_sha[:7]} on main as {name} <{email}>")
    push_with_token(repo, f"refs/tags/dart-v{new_version}:refs/tags/dart-v{new_version}", token)
    print(f"pushed tag dart-v{new_version}")
    return 0


if __name__ == "__main__":
    try:
        sys.exit(main())
    except AutomationError as exc:
        print(f"error: {exc}", file=sys.stderr)
        sys.exit(1)
