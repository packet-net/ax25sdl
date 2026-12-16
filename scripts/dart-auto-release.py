#!/usr/bin/env python3
"""Release spec/dart automatically when its generated lib changes on main.

Usage: python3 scripts/dart-auto-release.py [--dry-run] [--repo PATH]

Compares spec/dart/lib/ with the last dart-v* tag (or the 0.1.0 publish commit
1e95324 if there is no tag), bumps from the higher of the pubspec.yaml version
and the latest dart-v* tag (minor when a generated closed-set enum changed,
otherwise patch), prepends a CHANGELOG entry naming the ax25spec commit,
commits as the GitHub App's bot identity, and pushes main and the new tag
dart-v<version> in one atomic push so publish-pub.yml runs. It refuses when the
tag already exists on the remote. If main moved, it fetches, rebases the bump
commit and retries once; any failure raises or updates one issue "Automatic
Dart release failed: dart-v<version>". A dry run changes nothing locally and
pushes no commit or tag.

--expect-head SHA: do nothing unless HEAD is that commit (the ci run that
triggered this was for an older main; the later run will release).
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
    fetch_with_token,
    push_with_token,
    remote_ref_sha,
    repo_slug_or_origin,
    upsert_issue,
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
    parser.add_argument("--expect-head", default=None,
                        help="do nothing unless HEAD is this commit")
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


def version_key(version):
    return tuple(int(part) for part in version.split("."))


def release_failure_issue(repo, token, version, message):
    """Record a failed release in one issue; never raises over the original failure."""
    if not token:
        return
    try:
        slug = repo_slug_or_origin(repo)
        title = f"Automatic Dart release failed: dart-v{version}"
        body = f"The automatic release of dart-v{version} failed.\n\n{message}\n"
        upsert_issue(GitHubAPI(token), slug, title, body, False)
    except AutomationError as exc:
        print(f"could not record the failure in an issue: {exc}", file=sys.stderr)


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


def rebase_onto_remote_main(repo, token, name, email):
    """Fetch origin main and replay the local bump commit on it."""
    fetch_with_token(repo, "refs/heads/main", token)
    result = git(repo, "-c", f"user.name={name}", "-c", f"user.email={email}",
                 "-c", "commit.gpgsign=false", "rebase", "FETCH_HEAD", check=False)
    if result.returncode != 0:
        git(repo, "rebase", "--abort", check=False)
        raise AutomationError("main moved and the release commit does not rebase onto it: "
                              + (result.stderr or result.stdout or "").strip())


def publish_release(repo, token, name, email, new_version, initial_missing):
    tag = f"dart-v{new_version}"
    tag_ref = f"refs/tags/{tag}"
    if remote_ref_sha(repo, tag_ref, token):
        raise AutomationError(f"{tag} already exists on the remote; refusing to release over it")
    git(repo, "tag", tag, "HEAD")
    refspecs = ["HEAD:refs/heads/main", f"{tag_ref}:{tag_ref}"]
    if initial_missing:
        refspecs.append(f"refs/tags/{INITIAL_TAG}:refs/tags/{INITIAL_TAG}")
    try:
        push_with_token(repo, refspecs, token, atomic=True)
        return
    except AutomationError as first:
        print(f"push failed ({first}); fetching main, rebasing and retrying once")
    rebase_onto_remote_main(repo, token, name, email)
    if remote_ref_sha(repo, tag_ref, token):
        raise AutomationError(f"{tag} already exists on the remote; refusing to release over it")
    git(repo, "tag", "-f", tag, "HEAD")
    push_with_token(repo, refspecs, token, atomic=True)


def main():
    args = parse_args()
    repo = os.path.abspath(args.repo)
    dry_run = args.dry_run
    token = os.environ.get("GH_TOKEN")
    if not dry_run and not token:
        raise AutomationError("GH_TOKEN is required unless --dry-run is given")

    if args.expect_head:
        head = git_out(repo, "rev-parse", "HEAD")
        if head != args.expect_head:
            print(f"main is at {head[:7]}, not the {args.expect_head[:7]} that ci passed; "
                  "the later ci run will release")
            return 0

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
    pubspec_version = parse_version(pubspec)
    # Never go backwards: the higher of the manifest and the newest tag is what is current.
    version = pubspec_version
    if tags:
        tag_version = ".".join(str(part) for part in tag_key(tags[0]))
        if version_key(tag_version) > version_key(version):
            version = tag_version

    if diff.returncode == 0:
        print(f"spec/dart/lib is unchanged since {base_label}; {version} is current, nothing to release")
        if initial_missing:
            if dry_run:
                print(f"dry-run: would tag {INITIAL_TAG} on {BASE_COMMIT[:7]} (0.1.0 publish commit)")
            else:
                try:
                    git(repo, "tag", INITIAL_TAG, BASE_COMMIT)
                    push_with_token(repo, f"refs/tags/{INITIAL_TAG}:refs/tags/{INITIAL_TAG}", token)
                except AutomationError as exc:
                    release_failure_issue(repo, token, "0.1.0", str(exc))
                    raise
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
        print(f"dry-run: would commit, then push main and tag dart-v{new_version} atomically")
        print("dry-run: no commit, tag or push")
        return 0

    try:
        api = GitHubAPI(token)
        name, email = app_bot_identity(api, os.environ.get("APP_SLUG"))
        if initial_missing:
            git(repo, "tag", INITIAL_TAG, BASE_COMMIT)
        write_file(os.path.join(repo, PUBSPEC), new_pubspec)
        write_file(os.path.join(repo, CHANGELOG), new_changelog)
        git(repo, "add", PUBSPEC, CHANGELOG)
        commit_message = (
            f"Release ax25sdl {new_version}\n\n"
            f"Regenerated from ax25spec {sha}; {kind} bump because {reason}.\n"
        )
        git(repo, "-c", f"user.name={name}", "-c", f"user.email={email}",
            "-c", "commit.gpgsign=false", "commit", "-q", "-m", commit_message)
        publish_release(repo, token, name, email, new_version, initial_missing)
    except AutomationError as exc:
        release_failure_issue(repo, token, new_version, str(exc))
        raise
    if initial_missing:
        print(f"tagged {INITIAL_TAG} on {BASE_COMMIT[:7]} (0.1.0 publish commit)")
    print(f"committed {git_out(repo, 'rev-parse', 'HEAD')[:7]} on main as {name} <{email}>")
    print(f"pushed main and tag dart-v{new_version}")
    return 0


if __name__ == "__main__":
    try:
        sys.exit(main())
    except AutomationError as exc:
        print(f"error: {exc}", file=sys.stderr)
        sys.exit(1)
