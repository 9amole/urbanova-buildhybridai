// Check Git upload candidates without ever printing secret values.
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { execFileSync } from 'node:child_process';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const files = [...new Set(execFileSync('git', [
  '-c', `safe.directory=${root.replaceAll('\\', '/')}`, '-C', root,
  'ls-files', '--cached', '--others', '--exclude-standard', '-z',
], { encoding: 'utf8', maxBuffer: 20e6 }).split('\0').filter(Boolean))];
const failures = [];
const privatePath = /(^|\/)(?:\.agents|\.codex|\.vercel|node_modules|bin|obj|publish_backend)\/|^ai\/|^frontend\/dist\/|^backend\/src\/Urbanova.Api\/wwwroot\/|(^|\/)AppData\/(?:uploads|mail|reports)\/|(^|\/)appsettings\.(?:Local|Production)\.json$|(^|\/)\.env(?:\..+)?$|\.(?:zip|pfx|p12|pem|key|sqlite3|db|bak|log)$/i;
const patterns = [
  ['saved JWT', /\beyJ[A-Za-z0-9_-]{10,}\.[A-Za-z0-9_-]{15,}\.[A-Za-z0-9_-]{15,}/],
  ['provider token', /\b(?:gh[pousr]_[A-Za-z0-9]{30,}|github_pat_[A-Za-z0-9_]{30,}|AKIA[A-Z0-9]{16}|sk-[A-Za-z0-9_-]{25,})\b/],
  ['private key', /-----BEGIN (?:RSA |EC |OPENSSH )?PRIVATE KEY-----/],
];
// Inspect staged contents too: a sanitized working file can still have an old token staged.
try {
  const staged = execFileSync('git', [
    '-c', `safe.directory=${root.replaceAll('\\', '/')}`, '-C', root,
    'grep', '--cached', '-I', '-l', '-E',
    'eyJ[A-Za-z0-9_-]{10,}\\.[A-Za-z0-9_-]{15,}\\.[A-Za-z0-9_-]{15,}|gh[pousr]_[A-Za-z0-9]{30,}|github_pat_[A-Za-z0-9_]{30,}|AKIA[A-Z0-9]{16}|-----BEGIN (RSA |EC |OPENSSH )?PRIVATE KEY-----',
  ], { encoding: 'utf8', maxBuffer: 1e6 }).trim();
  for (const name of staged.split('\n').filter(Boolean)) failures.push(`${name}: secret pattern in Git index`);
} catch (error) {
  if (error.status !== 1) throw error; // git grep returns 1 when there are no matches.
}
for (const name of files) {
  const full = path.join(root, name);
  if (!fs.existsSync(full) || !fs.statSync(full).isFile()) continue;
  if (privatePath.test(name) && !/\.example$|\.env\.example$|\.env\.[^/]+\.example$/.test(name)) {
    failures.push(`${name}: private/generated file must not be tracked`);
    continue;
  }
  if (/\.(?:png|jpe?g|gif|webp|svg|ico|woff2?|ttf|pdf)$/i.test(name)) continue;
  const lines = fs.readFileSync(full, 'utf8').split(/\r?\n/);
  for (let i = 0; i < lines.length; i++) {
    for (const [label, pattern] of patterns) {
      if (pattern.test(lines[i])) failures.push(`${name}:${i + 1}: ${label}`);
    }
    if (/appsettings(?:\.[^/]+)?\.json$/.test(name)
        && /"(?:OtpHashKey|BridgeKey|Password)"\s*:\s*"[^"\s][^"]*"/.test(lines[i])) {
      failures.push(`${name}:${i + 1}: nonempty secret in shared settings`);
    }
    if (/^\s*(?:JWT_KEY|EMAIL_OTP_HASH_KEY|URBANOVA_BRIDGE_KEY|SQL_SERVER_PASSWORD)\s*=\s*\S/.test(lines[i]) && /\.env\.example$/.test(name)) {
      failures.push(`${name}:${i + 1}: examples must leave credentials empty`);
    }
  }
}
if (failures.length) {
  console.error(failures.join('\n'));
  process.exitCode = 1;
} else {
  console.log(`Repository hygiene passed (${files.length} Git upload candidates). This check does not inspect or rewrite Git history.`);
}
