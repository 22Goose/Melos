import { createHash } from 'node:crypto';
import { createReadStream } from 'node:fs';

export async function verifyFile(path, expected) {
  const hash = createHash('sha256');
  for await (const chunk of createReadStream(path)) hash.update(chunk);
  if (hash.digest('hex') !== expected) throw new Error(`SHA-256 mismatch: ${path}`);
}

// BUG-448. Match update tags such as V2.0 for manifest version 2.0.0.
function releaseTag(value) {
  if (typeof value !== 'string' || !/^(?:0|[1-9]\d*)(?:\.(?:0|[1-9]\d*)){2,3}$/.test(value)) return null;
  const parts = value.split('.');
  while (parts.length > 2 && parts.at(-1) === '0') parts.pop();
  return 'V' + parts.join('.');
}

export function verifyPublishedInstaller(version, installer, manifest) {
  const candidates = Array.isArray(manifest?.packages) ? manifest.packages.filter(pkg => pkg?.url === installer.href) : [];
  if (manifest?.schemaVersion !== 1 || manifest.product !== 'melos' ||
      !version || version !== releaseTag(manifest.version) || candidates.length !== 1 ||
      candidates[0].size !== installer.size || String(candidates[0].sha256).toLowerCase() !== installer.sha256) {
    throw new Error(`Installer and docs/latest.json disagree for ${version}. Use the verified published assets and update manifest.`);
  }
}
