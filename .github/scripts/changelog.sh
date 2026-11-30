#!/usr/bin/env bash
# Prints the "What's Changed" release notes for a commit range, one line per commit:
#
#   - <subject> (<short hash>) - @author, @co-author
#
# A squash-merged PR is a single commit authored by whoever opened it; everyone else who
# committed to it survives only as a Co-authored-by trailer. GitHub's GraphQL `authors`
# list includes those trailers and resolves each email to an account, so the credits come
# from there rather than from the git author name, which is not necessarily a login.
# Anyone GitHub cannot match to an account is listed by git name, without an @.
#
# Usage: changelog.sh <from>..<to>   (needs GITHUB_REPOSITORY and an authenticated gh)
set -euo pipefail

range="${1:?usage: changelog.sh <from>..<to>}"
repo="${GITHUB_REPOSITORY:?GITHUB_REPOSITORY is not set}"
owner="${repo%%/*}"
name="${repo#*/}"

# GraphQL caps how much one query may ask for; 50 commits per request stays well inside it.
batch_size=50

credits_file=$(mktemp)
trap 'rm -f "$credits_file"' EXIT

lookup_credits() {
  local query="query { repository(owner: \"$owner\", name: \"$name\") {" sha
  for sha in "$@"; do
    query+=" c$sha: object(oid: \"$sha\") { ... on Commit { oid authors(first: 20) { nodes { name user { login } } } } }"
  done
  query+=" } }"

  # Credits are a nicety; a failed lookup must not fail the release. Those commits fall
  # back to the git author name below.
  # shellcheck disable=SC2016 # the $x is jq's, not the shell's
  gh api graphql -f query="$query" --jq '
      def uniq: reduce .[] as $x ([]; if any(.[]; . == $x) then . else . + [$x] end);
      .data.repository[] | select(. != null)
      | "\(.oid)\t\([.authors.nodes[] | if .user then "@" + .user.login else .name end] | uniq | join(", "))"' \
    >> "$credits_file" ||
    echo "Could not look up commit authors on GitHub; using git author names." >&2
}

batch=()
for sha in $(git log --format='%H' "$range"); do
  batch+=("$sha")
  if ((${#batch[@]} == batch_size)); then
    lookup_credits "${batch[@]}"
    batch=()
  fi
done
if ((${#batch[@]} > 0)); then
  lookup_credits "${batch[@]}"
fi

echo "## What's Changed"
git log --format='%H%x09%h%x09%an%x09%s' "$range" | awk -F '\t' '
  NR == FNR { credits[$1] = $2; next }
  {
    subject = $0
    for (i = 0; i < 3; i++) sub(/^[^\t]*\t/, "", subject)
    print "- " subject " (" $2 ") - " (($1 in credits) ? credits[$1] : $3)
  }' "$credits_file" -
