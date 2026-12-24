#!/usr/bin/env python3
"""Select container tags that a GitHub Actions rerun may safely publish."""

from __future__ import annotations

import argparse
import json
import os
import re
import sys
import urllib.error
import urllib.parse
import urllib.request
from collections.abc import Sequence
from typing import Any


SEMVER_TAG_PATTERN = re.compile(
    r"^v(?:0|[1-9][0-9]*)\."
    r"(?:0|[1-9][0-9]*)\."
    r"(?:0|[1-9][0-9]*)"
    r"(?:-(?:[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*))?$"
)
SHA_PATTERN = re.compile(r"^[0-9a-fA-F]{40}$")


class GitHubApiError(RuntimeError):
    """Raised when current repository state cannot be proved."""


def image_tag_name(image_reference: str) -> str:
    tail = image_reference.rsplit("/", 1)[-1]
    if ":" not in tail or "@" in tail:
        raise ValueError(f"Expected a tagged image reference, got {image_reference!r}")
    return tail.rsplit(":", 1)[1]


def parse_candidates(raw_tags: str) -> list[tuple[str, str]]:
    candidates: list[tuple[str, str]] = []
    seen: set[str] = set()
    for line in raw_tags.splitlines():
        reference = line.strip()
        if not reference or reference in seen:
            continue
        seen.add(reference)
        candidates.append((reference, image_tag_name(reference)))
    return candidates


def select_publish_tags(
    *,
    ref_type: str,
    ref_name: str,
    event_sha: str,
    metadata_tags: str,
    current_ref_sha: str | None = None,
    tag_suffix: str = "",
) -> list[str]:
    if SHA_PATTERN.fullmatch(event_sha) is None:
        raise ValueError("GITHUB_SHA must be a full 40-character commit SHA")
    if tag_suffix not in ("", "-arm64"):
        raise ValueError(f"Unsupported image tag suffix {tag_suffix!r}")

    candidates = parse_candidates(metadata_tags)
    sha_tag = f"sha-{event_sha.lower()}{tag_suffix}"
    if not any(tag_name == sha_tag for _, tag_name in candidates):
        raise ValueError(f"Metadata did not produce required tag {sha_tag!r}")

    allowed = {sha_tag}
    ref_is_current = (
        current_ref_sha is not None
        and current_ref_sha.lower() == event_sha.lower()
    )
    if ref_is_current and ref_type == "branch" and ref_name == "main":
        allowed.add(f"latest{tag_suffix}")
        if not tag_suffix:
            allowed.add("edge")
    elif (
        not tag_suffix
        and ref_is_current
        and ref_type == "tag"
        and SEMVER_TAG_PATTERN.fullmatch(ref_name)
    ):
        allowed.add(ref_name[1:])

    return [reference for reference, tag_name in candidates if tag_name in allowed]


class GitHubClient:
    def __init__(self, api_url: str, repository: str, token: str) -> None:
        self._api_url = api_url.rstrip("/")
        self._repository = urllib.parse.quote(repository, safe="/")
        self._token = token

    def get_json(self, path: str) -> Any:
        try:
            request = urllib.request.Request(
                f"{self._api_url}{path}",
                headers={
                    "Accept": "application/vnd.github+json",
                    "Authorization": f"Bearer {self._token}",
                    "X-GitHub-Api-Version": "2022-11-28",
                    "User-Agent": "hopage-publish-tag-selector",
                },
            )
            with urllib.request.urlopen(request, timeout=15) as response:
                return json.load(response)
        except (OSError, ValueError, urllib.error.HTTPError) as error:
            raise GitHubApiError(f"GitHub API request failed for {path}: {error}") from error

    def ref_commit_sha(self, ref_type: str, ref_name: str) -> str:
        namespace = {"branch": "heads", "tag": "tags"}.get(ref_type)
        if namespace is None:
            raise ValueError(f"Unsupported GitHub ref type {ref_type!r}")
        qualified_ref = f"refs/{namespace}/{ref_name}"
        encoded_ref = urllib.parse.quote(qualified_ref, safe="")
        payload = self.get_json(
            f"/repos/{self._repository}/commits/{encoded_ref}"
        )
        if not isinstance(payload, dict) or not isinstance(payload.get("sha"), str):
            raise GitHubApiError("GitHub commit response did not contain a SHA")
        return payload["sha"]


def require_environment(name: str) -> str:
    value = os.environ.get(name, "").strip()
    if not value:
        raise ValueError(f"Required environment variable {name} is empty")
    return value


def write_github_output(path: str, tags: Sequence[str]) -> None:
    delimiter = "HOPAGE_PUBLISH_TAGS"
    with open(path, "a", encoding="utf-8") as output:
        output.write(f"tags<<{delimiter}\n")
        output.write("\n".join(tags))
        output.write(f"\n{delimiter}\n")


def run() -> int:
    ref_type = require_environment("GITHUB_REF_TYPE")
    ref_name = require_environment("GITHUB_REF_NAME")
    event_sha = require_environment("GITHUB_SHA")
    metadata_tags = require_environment("METADATA_TAGS")
    output_path = require_environment("GITHUB_OUTPUT")
    client = GitHubClient(
        require_environment("GITHUB_API_URL"),
        require_environment("GITHUB_REPOSITORY"),
        require_environment("GITHUB_TOKEN"),
    )

    current_ref_sha: str | None = None
    try:
        if (ref_type == "branch" and ref_name == "main") or ref_type == "tag":
            current_ref_sha = client.ref_commit_sha(ref_type, ref_name)
    except GitHubApiError as error:
        print(f"warning: {error}; publishing only the commit SHA tag", file=sys.stderr)

    selected = select_publish_tags(
        ref_type=ref_type,
        ref_name=ref_name,
        event_sha=event_sha,
        metadata_tags=metadata_tags,
        current_ref_sha=current_ref_sha,
        tag_suffix=os.environ.get("TAG_SUFFIX", "").strip(),
    )
    write_github_output(output_path, selected)
    print("Selected publish tags:")
    for tag in selected:
        print(f"  {tag}")
    return 0


def run_self_test() -> int:
    sha = "a" * 40
    other_sha = "b" * 40
    image = "ghcr.io/example/navigation"

    def choose(
        ref_type: str,
        ref_name: str,
        tags: str,
        *,
        ref_sha: str | None = None,
    ) -> list[str]:
        metadata = "\n".join(f"{image}:{tag}" for tag in tags.split())
        return [
            image_tag_name(item)
            for item in select_publish_tags(
                ref_type=ref_type,
                ref_name=ref_name,
                event_sha=sha,
                metadata_tags=metadata,
                current_ref_sha=ref_sha,
            )
        ]

    assert choose(
        "branch",
        "main",
        f"latest edge 9.9.9 sha-{sha}",
        ref_sha=sha,
    ) == ["latest", "edge", f"sha-{sha}"]
    assert choose(
        "branch",
        "main",
        f"latest edge sha-{sha}",
        ref_sha=other_sha,
    ) == [f"sha-{sha}"]
    assert choose("branch", "main", f"latest edge sha-{sha}") == [f"sha-{sha}"]
    assert choose(
        "tag",
        "v2.1.4",
        f"2.1.4 2.1 latest sha-{sha}",
        ref_sha=sha,
    ) == ["2.1.4", f"sha-{sha}"]
    assert choose(
        "tag",
        "v2.2.0-rc.1",
        f"2.2.0-rc.1 2.2 latest sha-{sha}",
        ref_sha=sha,
    ) == ["2.2.0-rc.1", f"sha-{sha}"]
    assert choose(
        "tag",
        "v2.1.4",
        f"2.1.4 sha-{sha}",
        ref_sha=other_sha,
    ) == [f"sha-{sha}"]
    assert choose("tag", "v2.1.4", f"2.1.4 sha-{sha}") == [f"sha-{sha}"]

    arm64_metadata = "\n".join(
        (
            f"{image}:latest-arm64",
            f"{image}:sha-{sha}-arm64",
        )
    )
    assert [
        image_tag_name(item)
        for item in select_publish_tags(
            ref_type="branch",
            ref_name="main",
            event_sha=sha,
            metadata_tags=arm64_metadata,
            current_ref_sha=sha,
            tag_suffix="-arm64",
        )
    ] == ["latest-arm64", f"sha-{sha}-arm64"]
    assert [
        image_tag_name(item)
        for item in select_publish_tags(
            ref_type="branch",
            ref_name="main",
            event_sha=sha,
            metadata_tags=arm64_metadata,
            current_ref_sha=other_sha,
            tag_suffix="-arm64",
        )
    ] == [f"sha-{sha}-arm64"]

    try:
        choose("branch", "main", "edge", ref_sha=sha)
    except ValueError as error:
        assert "required tag" in str(error)
    else:
        raise AssertionError("A missing SHA candidate must fail")

    client = GitHubClient("https://api.example.test", "example/navigation", "token")
    requested_paths: list[str] = []

    def fake_get_json(path: str) -> Any:
        requested_paths.append(path)
        return {"sha": sha}

    client.get_json = fake_get_json  # type: ignore[method-assign]
    assert client.ref_commit_sha("tag", "release/v1.0.0") == sha
    assert requested_paths == [
        "/repos/example/navigation/commits/refs%2Ftags%2Frelease%2Fv1.0.0"
    ]

    try:
        GitHubClient("not-a-url", "example/navigation", "token").ref_commit_sha(
            "branch",
            "main",
        )
    except GitHubApiError:
        pass
    else:
        raise AssertionError("An unusable GitHub API must fail closed")

    print("select-publish-tags self-test passed")
    return 0


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--self-test", action="store_true")
    args = parser.parse_args()
    return run_self_test() if args.self_test else run()


if __name__ == "__main__":
    raise SystemExit(main())
