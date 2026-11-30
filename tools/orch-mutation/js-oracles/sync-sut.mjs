import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const repoRoot = path.resolve(here, '..', '..', '..');
const sutDir = path.join(here, 'sut');

fs.mkdirSync(sutDir, { recursive: true });

const copies = [
  [path.join(repoRoot, 'scripts', 'orch', 'world-viewer', 'interior-lab', 'interior-oracles.js'), 'interior-oracles.js'],
  [path.join(repoRoot, 'scripts', 'orch', 'world-viewer', 'fence-termination.js'), 'fence-termination.js']
];

const gameSimDir = path.join(repoRoot, 'scripts', 'orch', 'game-sim');
for (const name of fs.readdirSync(gameSimDir)) {
  if (/^unity-realistic-lots-.*\.js$/i.test(name)) {
    copies.push([path.join(gameSimDir, name), name]);
  }
}

for (const [src, destName] of copies) {
  if (!fs.existsSync(src)) {
    throw new Error(`Missing read-only oracle source: ${src}`);
  }
  fs.copyFileSync(src, path.join(sutDir, destName));
}
