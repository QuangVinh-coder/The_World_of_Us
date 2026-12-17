#!/usr/bin/env node
/**
 * Purpose: Inspect exact Git staged content (index blobs, never working-tree files)
 * before allowing a commit to proceed.
 * Rationale: Prevents accidental commits of API keys, access tokens, credentials,
 * database connection strings with passwords, forbidden machine-local config files,
 * or large binary assets lacking Git LFS pointer tracking.
 * Consequence of incorrect handling: Sensitive credentials or multi-megabyte raw
 * binaries enter permanent Git commit history, risking security breaches or quota exhaustion.
 * Note: Automated pattern scanning reduces risk but does NOT guarantee absolute absence of secrets.
 */

import { execFileSync } from "node:child_process";
import path from "node:path";

// Git command execution timeout in milliseconds (15s prevents hung git subprocesses while allowing multi-file index inspection).
const GIT_COMMAND_TIMEOUT_MILLISECONDS = 15000;

// Maximum staged text blob size inspected line-by-line (2 MiB covers all governance, JSON, C#, HLSL, and small Unity YAML files without stalling commits).
const MAXIMUM_SCANNED_TEXT_BYTES = 2 * 1024 * 1024;

// Maximum line length evaluated by regular expressions (4000 characters prevents catastrophic regex backtracking on minified lines).
const MAXIMUM_SCANNED_LINE_LENGTH = 4000;

// Maximum non-LFS binary file size permitted in standard Git (64 KiB catches stray un-tracked binary assets while allowing tiny engine metadata if ever applicable).
const MAXIMUM_NON_LFS_BINARY_BYTES = 64 * 1024;

// Minimum entropy threshold for alphanumeric candidate secrets (3.6 bits/char separates random API tokens from ordinary camelCase code identifiers).
const MINIMUM_MIXED_SECRET_ENTROPY = 3.6;

// Minimum entropy threshold for alphabetic-only candidate secrets (4.1 bits/char with >= 24 length catches high-entropy base64 keys without false-flagging prose).
const MINIMUM_ALPHA_SECRET_ENTROPY = 4.1;

// Minimum length for alphabetic-only high-entropy strings (24 characters avoids flagging descriptive English class or method names).
const MINIMUM_ALPHA_SECRET_LENGTH = 24;

// Purpose: Reject staged files that belong to machine-local credentials, IDE caches,
// or Policy 6C local-only directories/files even if forced into the index with `git add -f`.
// Rationale: `.gitignore` prevents accidental staging of untracked paths, but `git add -f` or
// stale index entries can bypass `.gitignore`; enforcing fail-closed regex guards here guarantees
// Policy 6C local-only paths never re-enter commit history.
// Consequence of omission: A forced `git add -f` could leak local governance rules, internal docs,
// MCP templates, raw DCC sources, or QA artifacts into public or shared Git commits.
const FORBIDDEN_PATH_PATTERNS = [
  { pattern: /(?:^|\/)\.env(?:\..+)?$/i, allow: /(?:^|\/)\.env\.example$/i, reason: "Local .env environment file" },
  { pattern: /^\.agents\//i, allow: null, reason: "Policy 6C local-only governance directory (.agents/)" },
  { pattern: /^docs\//i, allow: null, reason: "Policy 6C local-only documentation directory (docs/)" },
  { pattern: /^AGENTS\.md$/i, allow: null, reason: "Policy 6C local-only multi-agent governance router (AGENTS.md)" },
  { pattern: /^QA_Artifacts\//i, allow: null, reason: "Policy 6C local-only QA evidence directory (QA_Artifacts/)" },
  { pattern: /^ArtSource\//i, allow: null, reason: "Policy 6C local-only DCC art source directory (ArtSource/)" },
  { pattern: /^Contracts\/mcp_suite_lock\.json$/i, allow: null, reason: "Policy 6C local-only MCP suite lockfile (Contracts/mcp_suite_lock.json)" },
  { pattern: /^Contracts\/mcp_config\.template\.json$/i, allow: null, reason: "Policy 6C local-only MCP configuration template (Contracts/mcp_config.template.json)" },
  { pattern: /^(?:Library|Temp|Obj|Logs|UserSettings|Build|Builds|MemoryCaptures|Recordings)\//i, allow: null, reason: "Unity generated cache/build directory" },
  { pattern: /\.(?:pem|key|p12|pfx|suo|user|blend1|blend2|blend3|kra~)$/i, allow: null, reason: "Forbidden private key, IDE user preference, or DCC backup file" },
  { pattern: /\.(?:csproj|sln)$/i, allow: /^Server\/.+\.(?:csproj|sln)$/i, reason: "Unity-generated IDE project file (standalone .NET solutions/projects are permitted only under Server/**)" },
  { pattern: /(?:^|\/)(?:secrets|credentials)\.json$/i, allow: null, reason: "Forbidden local credentials file" },
  { pattern: /(?:^|\/)kaggle\.json$/i, allow: null, reason: "Forbidden local Kaggle API credentials file (kaggle.json)" },
];

const LFS_REQUIRED_EXTENSIONS = new Set([
  ".fbx", ".glb", ".bin", ".obj", ".dae", ".abc", ".usd", ".usdc", ".usdz", ".blend",
  ".png", ".jpg", ".jpeg", ".tga", ".tif", ".tiff", ".bmp", ".psd", ".psb", ".kra",
  ".exr", ".hdr", ".dds", ".ktx", ".ktx2", ".cubemap", ".rendertexture",
  ".wav", ".mp3", ".ogg", ".flac", ".aif", ".aiff", ".mp4", ".mov", ".webm",
  ".ttf", ".otf", ".dll", ".so", ".dylib", ".zip", ".7z", ".tgz",
]);

const PLACEHOLDER_VALUE_REGEX = /^(?:<[^>]+>|\$\{[^}]+\}|\{\{[^}]+\}\}|%[A-Z0-9_]+%|YOUR_[A-Z0-9_]+|EXAMPLE_[A-Z0-9_]+|CHANGEME|PLACEHOLDER|REDACTED|\[REDACTED\]|TODO|TBD|NULL|NONE|UNDEFINED)$/i;

const SENSITIVE_IDENTIFIER_FRAGMENT = "(?:secret|token|passwd|password|pwd|api[_-]?key|private[_-]?key|access[_-]?key|signing[_-]?key|webhook[_-]?key|jwt[_-]?key|client[_-]?secret|connection[_-]?string|auth[_-]?key)"; // secret-scan: allow -- identifier pattern list used by scanner itself

const SECRET_RULES = [
  {
    classification: "DEFINITE",
    category: "Private Key Block (PEM/OpenSSH)",
    regex: /-----BEGIN (?:RSA |EC |OPENSSH |DSA |PGP |ENCRYPTED )?PRIVATE KEY-----/g,
  },
  {
    classification: "DEFINITE",
    category: "Authenticated Database/Service Connection URI",
    isConnectionUri: true,
    regex: /\b(?:postgres(?:ql)?|mongodb(?:\+srv)?|mysql|redis|amqps?):\/\/[^\s:@/"'`]+:([^\s@/"'`]{3,})@([^\s/"'`:?]+)/gi,
  },
  {
    classification: "DEFINITE",
    category: "GitHub Personal/App/OAuth Token",
    regex: /\b((?:gh[pousr]_[A-Za-z0-9]{30,})|(?:github_pat_[A-Za-z0-9_]{30,}))\b/g,
  },
  {
    classification: "DEFINITE",
    category: "AWS Access Key ID",
    regex: /\b(AKIA[0-9A-Z]{16})\b/g,
  },
  {
    classification: "DEFINITE",
    category: "Google API Key",
    regex: /\b(AIza[0-9A-Za-z_-]{35})\b/g,
  },
  {
    classification: "DEFINITE",
    category: "Cloud / AI Provider Secret Key",
    regex: /\b((?:sk-(?:live|test|proj)-[A-Za-z0-9_-]{20,})|(?:xox[baprs]-[A-Za-z0-9-]{12,}))\b/g,
  },
  // Purpose: Block Hugging Face (hf_) and Kaggle (KGAT_) API tokens before commit creation.
  // Rationale: Case-sensitive (/g) matching with strictly alphanumeric suffixes ([A-Za-z0-9])
  // catches real provider tokens while preventing snake_case identifiers (such as KGAT_PREFIX_RULE)
  // from causing false-positive self-blocks.
  // Consequence of incorrect handling: Case-insensitive (/gi) or underscore-tolerant suffixes would
  // block legitimate source identifiers, whereas omitting these rules risks leaking model/dataset keys.
  {
    classification: "DEFINITE",
    category: "Hugging Face Access Token",
    regex: /\b(hf_[A-Za-z0-9]{20,})\b/g,
  },
  {
    classification: "DEFINITE",
    category: "Kaggle API Token",
    regex: /\b(KGAT_[A-Za-z0-9]{16,})\b/g,
  },
  {
    classification: "SUSPICIOUS",
    category: "JSON Web Token (JWT)",
    regex: /\b(eyJ[A-Za-z0-9_-]{10,}\.eyJ[A-Za-z0-9_-]{10,}\.[A-Za-z0-9_-]{10,})\b/g,
  },
  {
    classification: "SUSPICIOUS",
    category: "Hardcoded Bearer Credential",
    regex: /\bBearer\s+([A-Za-z0-9._~+/-]{20,}=*)/g,
  },
  {
    classification: "SUSPICIOUS",
    category: "High-Entropy Value Assigned to Sensitive Identifier",
    requireHighEntropy: true,
    regex: new RegExp(`(?<![\\w.-])[\\w.-]*${SENSITIVE_IDENTIFIER_FRAGMENT}[\\w-]*["']?\\s*[:=]\\s*["'\`]([^"'\`\\s]{12,})["'\`]`, "gi"),
  },
  {
    classification: "SUSPICIOUS",
    category: "Unquoted Environment Assignment to Sensitive Identifier",
    requireHighEntropy: true,
    regex: new RegExp(`(?:^|[\\s"'=])(?:export\\s+)?(?=[A-Z0-9_]*${SENSITIVE_IDENTIFIER_FRAGMENT.toUpperCase()})[A-Z][A-Z0-9_]*=([^\\s"'\`#;]{12,})`, "g"),
  },
];

function runGitBuffer(args) {
  return execFileSync("git", args, {
    timeout: GIT_COMMAND_TIMEOUT_MILLISECONDS,
    maxBuffer: 32 * 1024 * 1024,
    stdio: ["ignore", "pipe", "pipe"],
  });
}

function calculateShannonEntropy(value) {
  const frequencies = new Map();
  for (const character of value) {
    frequencies.set(character, (frequencies.get(character) || 0) + 1);
  }
  let entropy = 0;
  for (const count of frequencies.values()) {
    const probability = count / value.length;
    entropy -= probability * Math.log2(probability);
  }
  return entropy;
}

function isLikelyRandomSecret(candidate) {
  if (!candidate || PLACEHOLDER_VALUE_REGEX.test(candidate)) {
    return false;
  }
  if (/^\^|\(\?[=!:<]|\\[dwsbDWSB]/.test(candidate)) {
    return false;
  }
  const segments = candidate.split(/[-_.]/);
  if (segments.length >= 3 && segments.every((part) => part.length <= 12 && /^[A-Za-z]*\d{0,2}$/.test(part))) {
    return false;
  }
  const entropy = calculateShannonEntropy(candidate);
  if (/[A-Za-z]/.test(candidate) && /\d/.test(candidate)) {
    return entropy >= MINIMUM_MIXED_SECRET_ENTROPY;
  }
  return candidate.length >= MINIMUM_ALPHA_SECRET_LENGTH && entropy >= MINIMUM_ALPHA_SECRET_ENTROPY;
}

function isGitLfsPointerBuffer(buffer) {
  if (buffer.length > 1024) {
    return false;
  }
  const text = buffer.toString("utf8");
  return text.startsWith("version https://git-lfs.github.com/spec/v1\n") && text.includes("\noid sha256:");
}

function getStagedEntries() {
  const raw = runGitBuffer(["diff", "--cached", "--name-status", "-z"]).toString("utf8");
  if (!raw) {
    return [];
  }
  const tokens = raw.split("\0").filter((token) => token.length > 0);
  const entries = [];
  for (let index = 0; index < tokens.length; index++) {
    const status = tokens[index];
    const code = status[0];
    if (code === "R" || code === "C") {
      const targetPath = tokens[index + 2];
      index += 2;
      entries.push({ code, relativePath: targetPath });
    } else {
      const targetPath = tokens[index + 1];
      index += 1;
      if (code !== "D") {
        entries.push({ code, relativePath: targetPath });
      }
    }
  }
  return entries;
}

const stagedEntries = getStagedEntries();
const blockingViolations = [];
const exemptedFindings = [];

for (const entry of stagedEntries) {
  const normalizedPath = entry.relativePath.replace(/\\/g, "/");

  for (const rule of FORBIDDEN_PATH_PATTERNS) {
    if (rule.pattern.test(normalizedPath) && !(rule.allow && rule.allow.test(normalizedPath))) {
      blockingViolations.push({
        classification: "DEFINITE",
        category: "Forbidden Staged Path",
        location: normalizedPath,
        detail: rule.reason,
      });
    }
  }

  let stagedBuffer;
  try {
    stagedBuffer = runGitBuffer(["show", `:${normalizedPath}`]);
  } catch (error) {
    blockingViolations.push({
      classification: "DEFINITE",
      category: "Unreadable Staged Index Object",
      location: normalizedPath,
      detail: "Failed to read staged blob from Git index.",
    });
    continue;
  }

  const extension = path.extname(normalizedPath).toLowerCase();
  const lfsPointer = isGitLfsPointerBuffer(stagedBuffer);
  const containsNullByte = stagedBuffer.includes(0);

  if (LFS_REQUIRED_EXTENSIONS.has(extension) && stagedBuffer.length > 0 && !lfsPointer) {
    blockingViolations.push({
      classification: "DEFINITE",
      category: "Binary Extension Not Tracked by Git LFS",
      location: normalizedPath,
      detail: `Extension '${extension}' (${stagedBuffer.length} bytes) was staged as raw Git object instead of a Git LFS pointer.`,
    });
    continue;
  }

  if (containsNullByte && !lfsPointer && stagedBuffer.length > MAXIMUM_NON_LFS_BINARY_BYTES) {
    blockingViolations.push({
      classification: "DEFINITE",
      category: "Large Unmanaged Binary Blob",
      location: normalizedPath,
      detail: `Binary blob (${stagedBuffer.length} bytes) exceeds ${MAXIMUM_NON_LFS_BINARY_BYTES}-byte non-LFS threshold.`,
    });
    continue;
  }

  if (lfsPointer || containsNullByte || stagedBuffer.length > MAXIMUM_SCANNED_TEXT_BYTES) {
    continue;
  }

  const lines = stagedBuffer.toString("utf8").split(/\r?\n/);
  for (let lineIndex = 0; lineIndex < lines.length; lineIndex++) {
    const line = lines[lineIndex];
    if (line.length === 0 || line.length > MAXIMUM_SCANNED_LINE_LENGTH) {
      continue;
    }

    const allowDirectiveMatch = line.match(/secret-scan:\s*allow\s*--\s*(.+)$/i);

    for (const secretRule of SECRET_RULES) {
      secretRule.regex.lastIndex = 0;
      for (const match of line.matchAll(secretRule.regex)) {
        const capturedSecret = match[1] || "";
        if (capturedSecret && PLACEHOLDER_VALUE_REGEX.test(capturedSecret)) {
          continue;
        }
        if (secretRule.requireHighEntropy && !isLikelyRandomSecret(capturedSecret)) {
          continue;
        }

        let effectiveClassification = secretRule.classification;
        if (secretRule.isConnectionUri) {
          const passwordPart = match[1] || "";
          const hostPart = match[2] || "";
          if (/^(?:password|passwd|pwd|secret|postgres|admin|user)$/i.test(passwordPart) && /^(?:localhost|127\.0\.0\.1|example\.com)$/i.test(hostPart)) {
            effectiveClassification = "SUSPICIOUS";
          }
        }

        if (allowDirectiveMatch && allowDirectiveMatch[1].trim().length >= 5) {
          exemptedFindings.push({
            location: `${normalizedPath}:${lineIndex + 1}`,
            category: secretRule.category,
            justification: allowDirectiveMatch[1].trim(),
          });
          continue;
        }

        const redactedLengthNote = capturedSecret
          ? `[REDACTED value, length=${capturedSecret.length}]`
          : "[REDACTED pattern match]";

        blockingViolations.push({
          classification: effectiveClassification,
          category: secretRule.category,
          location: `${normalizedPath}:${lineIndex + 1}`,
          detail: redactedLengthNote,
        });
      }
    }
  }
}

console.log(`[pre-commit] Inspected ${stagedEntries.length} staged index file(s). (Note: automated scan is a local safeguard, not an absolute guarantee.)`);

if (exemptedFindings.length > 0) {
  console.log(`[pre-commit] Exempted with documented justification (${exemptedFindings.length}):`);
  for (const item of exemptedFindings) {
    console.log(`  [EXEMPTED] ${item.location} | ${item.category} | Reason: ${item.justification}`);
  }
}

if (blockingViolations.length > 0) {
  const definiteCount = blockingViolations.filter((item) => item.classification === "DEFINITE").length;
  const suspiciousCount = blockingViolations.filter((item) => item.classification === "SUSPICIOUS").length;
  console.error(`[pre-commit] COMMIT BLOCKED: DEFINITE=${definiteCount}, SUSPICIOUS=${suspiciousCount}`);
  for (const violation of blockingViolations) {
    console.error(`  [${violation.classification}] ${violation.location} | ${violation.category} | ${violation.detail}`);
  }
  process.exit(1);
}

process.exit(0);
