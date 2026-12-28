"""Prepare a release of A Realm Reorganized+ on this computer.

The script checks the repository, builds the Release configuration, runs the tests and
writes these files to publish/<version>/:

    latest.zip        the package that Dalamud downloads
    notes.md          a draft of the release notes
    feed-entry.json   the plugin's entry for the custom repository feed

It publishes nothing. It does not push, tag, make a GitHub release or change the site.
At the end it prints the commands for those steps, for a person to run.

    python tools/release.py            a release: a failed check stops the script
    python tools/release.py --trial    a trial: a failed check is only a warning
"""

import argparse
import io
import json
import re
import shutil
import subprocess
import sys
import time
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
PROJECT = ROOT / "ARealmReorganized"
SOLUTION = ROOT / "ARealmReorganized.sln"
CSPROJ = PROJECT / "ARealmReorganized.csproj"
MANIFEST = PROJECT / "ARealmReorganizedPlus.json"
WHATS_NEW = PROJECT / "Logic" / "WhatsNew.cs"
README = ROOT / "README.md"
PACKAGE = PROJECT / "bin" / "Release" / "ARealmReorganizedPlus" / "latest.zip"
PACKAGED_MANIFEST = "ARealmReorganizedPlus.json"

BRANCH = "plus"
REMOTE = "release"
REMOTE_BRANCH = "main"
FEED_URL = "https://xiv.eternalpose.io/repo.json"
TERMS = ("This plugin automates item moves, which is against the game's terms of service. "
         "Use it at your own risk. It is tested on the English client only.")

# The order of the keys in a feed entry.
FEED_KEYS = [
    "Author", "Name", "InternalName", "AssemblyVersion", "TestingAssemblyVersion", "Punchline",
    "Description", "ApplicableVersion", "RepoUrl", "Tags", "CategoryTags", "DalamudApiLevel", "IconUrl",
    "AcceptsFeedback", "IsHide", "IsTestingExclusive", "DownloadLinkInstall", "DownloadLinkUpdate",
    "DownloadLinkTesting", "LastUpdate", "Changelog",
]


def read(path):
    with io.open(path, encoding="utf-8") as handle:
        return handle.read()


def write(path, text):
    with io.open(path, "w", encoding="utf-8", newline="\n") as handle:
        handle.write(text)


def run(args, check=True):
    """Run a command in the repository and return (exit code, output)."""
    done = subprocess.run(args, cwd=ROOT, capture_output=True, text=True, encoding="utf-8", errors="replace")
    output = (done.stdout or "") + (done.stderr or "")
    if check and done.returncode != 0:
        print(output.strip())
        sys.exit(f"STOPPED: the command failed: {' '.join(str(a) for a in args)}")
    return done.returncode, output.strip("\r\n")


def version_of_project():
    found = re.search(r"<Version>\s*(\d+)\.(\d+)\.(\d+)\s*</Version>", read(CSPROJ))
    if not found:
        sys.exit(f"STOPPED: no <Version> with three numbers in {CSPROJ.name}.")
    return tuple(int(part) for part in found.groups())


def changelog_sentence(version_text):
    """The sentence of this version in the README changelog, or None."""
    found = re.search(r"^- \*\*" + re.escape(version_text) + r"\*\* — (.+)$", read(README), re.MULTILINE)
    return found.group(1).strip() if found else None


def whats_new_changes(version):
    """The changes of this version in WhatsNew.cs, or an empty list."""
    text = read(WHATS_NEW)
    start = re.search(r"new\(new Version\(%d, %d, %d\)," % version, text)
    if not start:
        return []
    rest = text[start.end():]
    end = re.search(r"new\(new Version\(|^\s*\];", rest, re.MULTILINE)
    block = rest[:end.start()] if end else rest
    changes = []
    for line in block.splitlines():
        found = re.match(r'\s*"((?:[^"\\]|\\.)*)",?\s*$', line)
        if found:
            changes.append(found.group(1).replace('\\"', '"').replace("\\\\", "\\"))
    return changes


def repository_url():
    """The web address of the release remote, without '.git'."""
    code, url = run(["git", "remote", "get-url", REMOTE], check=False)
    if code != 0:
        return None
    return re.sub(r"\.git$", "", url.strip())


def checks(version, tag):
    """Return (failures, warnings) as lists of sentences."""
    failures, warnings = [], []
    version_text = "%d.%d.%d" % version

    _, branch = run(["git", "rev-parse", "--abbrev-ref", "HEAD"])
    if branch != BRANCH:
        failures.append(f"The branch is '{branch}'. A release is made from '{BRANCH}'.")

    _, changed = run(["git", "status", "--porcelain", "--untracked-files=all"])
    if changed:
        failures.append("There are changed or new files that are not committed:\n      " + changed.replace("\n", "\n      "))

    _, local_tag = run(["git", "tag", "--list", tag])
    if local_tag:
        failures.append(f"The tag {tag} is in this repository already. Is the version number new?")

    url = repository_url()
    if url is None:
        failures.append(f"There is no remote with the name '{REMOTE}'.")
    else:
        code, remote_tag = run(["git", "ls-remote", "--tags", REMOTE, f"refs/tags/{tag}"], check=False)
        if code != 0:
            warnings.append(f"The remote '{REMOTE}' did not answer, so the tag {tag} is not checked there.")
        elif remote_tag:
            failures.append(f"The tag {tag} is on the remote '{REMOTE}' already. Is the version number new?")
        # The push is one of the steps for a person, printed at the end, so a commit that
        # is not there yet is no failure. It is said, because the package must be built
        # from a commit that everybody can see.
        _, head = run(["git", "rev-parse", "HEAD"])
        code, remote_head = run(["git", "ls-remote", "--heads", REMOTE, f"refs/heads/{REMOTE_BRANCH}"], check=False)
        if code == 0 and remote_head.split("\t")[0].strip() != head.strip():
            warnings.append(f"This commit is not on '{REMOTE}/{REMOTE_BRANCH}' yet. Push it before you make the release.")
        manifest_url = json.loads(read(MANIFEST)).get("RepoUrl", "")
        if manifest_url != url:
            failures.append(f"The manifest has RepoUrl '{manifest_url}', but the remote '{REMOTE}' is '{url}'.")

    if changelog_sentence(version_text) is None:
        failures.append(f"The README changelog has no line for {version_text}.")

    if not whats_new_changes(version):
        failures.append(f"{WHATS_NEW.name} has no entry with changes for {version_text}.")

    return failures, warnings


def build_and_test():
    print("Build (Release) ...")
    # Everything is built anew. A project that did not change is not compiled again, and
    # its warnings are then not in the output either.
    _, output = run(["dotnet", "build", str(SOLUTION), "-c", "Release", "--no-incremental", "--nologo"])
    warned = re.search(r"(\d+) Warning\(s\)", output)
    if warned and int(warned.group(1)) > 0:
        print(output)
        sys.exit("STOPPED: the build has warnings.")
    print("Tests ...")
    _, output = run(["dotnet", "test", str(SOLUTION), "-c", "Release", "--no-build", "--nologo"])
    passed = re.search(r"Passed!.*", output)
    print("  " + (passed.group(0).strip() if passed else "The tests passed."))


def packaged_manifest(tag):
    if not PACKAGE.is_file():
        sys.exit(f"STOPPED: the build did not make {PACKAGE}.")
    with zipfile.ZipFile(PACKAGE) as package:
        if PACKAGED_MANIFEST not in package.namelist():
            sys.exit(f"STOPPED: {PACKAGE.name} has no {PACKAGED_MANIFEST}.")
        manifest = json.loads(package.read(PACKAGED_MANIFEST).decode("utf-8-sig"))
    if "v" + manifest.get("AssemblyVersion", "") != tag:
        sys.exit(f"STOPPED: the package has version {manifest.get('AssemblyVersion')}, not {tag[1:]}.")
    return manifest


def feed_entry(manifest, tag, sentence):
    link = f"{manifest['RepoUrl']}/releases/download/{tag}/latest.zip"
    entry = dict(manifest)
    entry.update({
        "TestingAssemblyVersion": None,
        "IsHide": False,
        "IsTestingExclusive": False,
        "DownloadLinkInstall": link,
        "DownloadLinkUpdate": link,
        "DownloadLinkTesting": link,
        "LastUpdate": str(int(time.time())),
        "Changelog": sentence or "",
    })
    return {key: entry[key] for key in FEED_KEYS if key in entry}


def notes(sentence, changes):
    parts = []
    if sentence:
        parts.append(sentence)
    if changes:
        parts.append("\n".join(f"- {change}" for change in changes))
    parts.append(f"Install it from the custom repository `{FEED_URL}`.")
    parts.append(TERMS)
    return "\n\n".join(parts) + "\n"


def main():
    parser = argparse.ArgumentParser(description="Prepare a release on this computer. Nothing is published.")
    parser.add_argument("--trial", action="store_true",
                        help="a failed check is only a warning, and the files go to publish/trial-<version>/")
    options = parser.parse_args()

    version = version_of_project()
    version_text = "%d.%d.%d" % version
    tag = f"v{version_text}.0"
    print(f"A Realm Reorganized+ {version_text} (tag {tag}){' - TRIAL' if options.trial else ''}")

    failures, warnings = checks(version, tag)
    for warning in warnings:
        print(f"  WARNING: {warning}")
    for failure in failures:
        print(f"  {'WARNING' if options.trial else 'FAILED'}: {failure}")
    if failures and not options.trial:
        sys.exit("STOPPED: correct the failed checks, then start the script again. Nothing was built.")
    if not failures:
        print("  All checks passed.")

    build_and_test()
    manifest = packaged_manifest(tag)

    sentence = changelog_sentence(version_text)
    changes = whats_new_changes(version)
    target = ROOT / "publish" / (f"trial-{version_text}" if options.trial else version_text)
    if target.exists():
        shutil.rmtree(target)
    target.mkdir(parents=True)
    shutil.copy2(PACKAGE, target / "latest.zip")
    write(target / "notes.md", notes(sentence, changes))
    write(target / "feed-entry.json", json.dumps(feed_entry(manifest, tag, sentence), indent=2, ensure_ascii=False) + "\n")

    shown = target.relative_to(ROOT).as_posix()
    print(f"\nThe files are in {shown}/: latest.zip, notes.md, feed-entry.json")
    if options.trial:
        print("This was a trial. Do not publish these files.")
        return

    repository = re.sub(r"^https://github\.com/", "", manifest["RepoUrl"])
    print("\nNothing is published. These steps are left, each one only with the owner's approval:")
    print(f"  1. git push {REMOTE} {BRANCH}:{REMOTE_BRANCH}")
    print(f"  2. gh release create {tag} \"{shown}/latest.zip\" --repo {repository} --target {REMOTE_BRANCH} "
          f"--title \"{manifest['Name']} {version_text}\" --notes-file \"{shown}/notes.md\"")
    print(f"  3. In the site feed (repo.json), replace this plugin's entry with {shown}/feed-entry.json, "
          "then publish the site.")
    print(f"  4. Make sure that {FEED_URL} shows version {tag[1:]}.")


if __name__ == "__main__":
    main()
