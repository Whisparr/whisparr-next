const DEFAULT_REPOSITORY = 'Whisparr/whisparr-next';

// Updates come from whichever GitHub repo GithubOwnerRepo names, so commit, issue and
// branch links have to point there rather than at a fixed repo.
function getRepositoryUrl(repository?: string | null) {
  return `https://github.com/${repository || DEFAULT_REPOSITORY}`;
}

export default getRepositoryUrl;
