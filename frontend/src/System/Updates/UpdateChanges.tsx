import React from 'react';
import MarkdownRenderer from 'Components/Markdown/MarkdownRenderer';
import getRepositoryUrl from './getRepositoryUrl';

interface UpdateChangesProps {
  title: string;
  changes: string[];
  repository?: string;
}

function UpdateChanges(props: Readonly<UpdateChangesProps>) {
  const { changes, repository } = props;

  if (!changes || changes.length === 0) {
    return null;
  }

  const uniqueChanges = [...new Set(changes)];
  const repositoryUrl = getRepositoryUrl(repository);

  return (
    <div>
      {uniqueChanges.map((change) => {
        // Linkify issue numbers
        let transformed = change.replace(
          /#\d{2,5}\b/g,
          (match) => `[${match}](${repositoryUrl}/issues/${match.substring(1)})`
        );
        // Linkify @mentions
        transformed = transformed.replace(
          /(^|\s)@(\w+)/g,
          (_match, p1, username) =>
            `${p1}[@${username}](https://github.com/${username})`
        );
        // Linkify commit short hashes in parentheses (e.g., (abc1234))
        transformed = transformed.replace(
          /\(([a-f0-9]{7,40})\)/gi,
          (_match, hash) => `([${hash}](${repositoryUrl}/commit/${hash}))`
        );
        // Linkify plain URLs not already inside markdown links
        transformed = transformed.replace(
          /(?<!\]\()https?:\/\/[\w\-.~:/?#[\]@!$&'()*+,;=%]+/g,
          (url) => `[${url}](${url})`
        );
        return (
          <div key={change}>
            <MarkdownRenderer>{transformed}</MarkdownRenderer>
          </div>
        );
      })}
    </div>
  );
}

export default UpdateChanges;
