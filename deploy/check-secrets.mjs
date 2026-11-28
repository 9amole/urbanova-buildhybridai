#!/usr/bin/env node
// PR-1A repository secret scan.
//
// Dependency-free, offline scan of the tracked working tree. It fails the build when a
// credential-shaped value is found and never prints the matched value itself — only the file,
// line and rule id. Run with `--self-test` to prove the rules detect synthetic secrets without
// touching the repository.
//
// This complements (and can later be replaced by) a dedicated scanner such as gitleaks; it
// exists so PR-1A has an executable secret-scanning gate with no new dependency.

import { readFileSync, readdirSync, statSync } from "node:fs";
import { dirname, extname, join, relative, sep } from "node:path";
import { fileURLToPath } from "node:url";

const ROOT = join(dirname(fileURLToPath(import.meta.url)), "..");

const SKIP_DIRS = new Set([
  ".git", "node_modules", "bin", "obj", "dist", ".vs", "TestResults", "AppData",
  "coverage", ".next", ".turbo", "publish",
]);

const SKIP_EXTENSIONS = new Set([
  ".png", ".jpg", ".jpeg", ".gif", ".ico", ".pdf", ".zip", ".7z", ".gz",
  ".dll", ".exe", ".pdb", ".so", ".dylib", ".woff", ".woff2", ".ttf", ".eot",
  ".map", ".snk", ".nupkg", ".db", ".mdf", ".ldf", ".webp", ".mp4",
]);

// Values that are public test fixtures or documented placeholders, not credentials.
const ALLOWED_VALUES = new Set([
  "Str0ng!Pass1",
  "PerfPass!123_Secure",
  "K6_Password!123",
  "abcdefgh",
  "Password123!",
  "ci-only-test-key-0123456789abcdef",
  "unit-test-only-signing-key-0123456789abcdef",
]);

const PLACEHOLDER_HINTS = [
  "example", "placeholder", "change_me", "changeme", "dummy", "fake",
  "redacted", "your-", "your_", "<", "${", "{{", "xxx",
];

const RULES = [
  { id: "private-key", re: /-----BEGIN (?:RSA |EC |DSA |OPENSSH |PGP )?PRIVATE KEY-----/ },
  { id: "aws-access-key", re: /\bAKIA[0-9A-Z]{16}\b/ },
  { id: "github-token", re: /\bgh[pousr]_[A-Za-z0-9]{36,}\b/ },
  { id: "slack-token", re: /\bxox[abprs]-[A-Za-z0-9-]{10,}\b/ },
  { id: "google-api-key", re: /\bAIza[0-9A-Za-z_-]{35}\b/ },
  { id: "provider-secret-key", re: /\bsk-[A-Za-z0-9]{32,}\b/ },
  {
    id: "assigned-secret",
    re: /\b(?:password|passwd|secret|api[_-]?key|apikey|access[_-]?token|client[_-]?secret)\b\s*[:=]\s*["']([^"'\s]{8,})["']/i,
  },
];

function isAllowedValue(value) {
  if (ALLOWED_VALUES.has(value)) return true;
  const lowered = value.toLowerCase();
  return PLACEHOLDER_HINTS.some((hint) => lowered.includes(hint));
}

function isBinary(buffer) {
  return buffer.includes(0);
}

function* walk(directory) {
  for (const entry of readdirSync(directory, { withFileTypes: true })) {
    if (entry.isDirectory()) {
      if (SKIP_DIRS.has(entry.name)) continue;
      yield* walk(join(directory, entry.name));
      continue;
    }
    if (!entry.isFile()) continue;
    if (SKIP_EXTENSIONS.has(extname(entry.name).toLowerCase())) continue;
    yield join(directory, entry.name);
  }
}

function scanText(text) {
  const findings = [];
  const lines = text.split(/\r?\n/);
  for (let index = 0; index < lines.length; index += 1) {
    const line = lines[index];
    if (line.includes("secret-scan: allow")) continue;
    for (const rule of RULES) {
      const match = rule.re.exec(line);
      if (!match) continue;
      if (rule.id === "assigned-secret" && isAllowedValue(match[1] ?? "")) continue;
      findings.push({ rule: rule.id, line: index + 1 });
      break;
    }
  }
  return findings;
}

function runSelfTest() {
  const synthetic = [
    ["aws-access-key", "AKIA" + "ABCDEFGHIJKLMNOP"],
    ["private-key", "-----BEGIN " + "RSA PRIVATE KEY-----"],
    ["assigned-secret", "password" + ' = "' + "Zx9" + "Qw8Er7Ty6" + '"'],
  ];

  let detected = 0;
  for (const [expected, sample] of synthetic) {
    const found = scanText(sample).some((finding) => finding.rule === expected);
    if (!found) {
      console.error(`self-test failed: rule '${expected}' did not detect its synthetic sample`);
      process.exit(2);
    }
    detected += 1;
  }

  const clean = scanText('password = ""\napiKey = "${API_KEY}"');
  if (clean.length > 0) {
    console.error("self-test failed: placeholders were reported as secrets");
    process.exit(2);
  }

  console.log(`self-test passed: ${detected} synthetic secrets detected, placeholders ignored`);
}

function main() {
  if (process.argv.includes("--self-test")) {
    runSelfTest();
    return;
  }

  const findings = [];
  let scanned = 0;

  for (const file of walk(ROOT)) {
    let buffer;
    try {
      buffer = readFileSync(file);
    } catch {
      continue;
    }
    if (isBinary(buffer)) continue;
    scanned += 1;
    const relativePath = relative(ROOT, file).split(sep).join("/");
    for (const finding of scanText(buffer.toString("utf8"))) {
      findings.push({ path: relativePath, ...finding });
    }
  }

  if (findings.length === 0) {
    console.log(`secret scan passed: ${scanned} files scanned, 0 findings`);
    return;
  }

  for (const finding of findings) {
    console.error(`${finding.path}:${finding.line}: ${finding.rule}`);
  }
  console.error(`secret scan failed: ${findings.length} finding(s) across ${scanned} scanned files`);
  process.exit(1);
}

main();
