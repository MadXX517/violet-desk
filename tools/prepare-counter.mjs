#!/usr/bin/env node
// Development helper: make sure server/bin/VioletCounter.exe exists for
// `npm start`. The packaged installer builds its own self-contained copy.

import { spawnSync } from 'node:child_process';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const ROOT = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const PROJECT_DIR = path.join(ROOT, 'tools', 'VioletCounter');
const PROJECT = path.join(PROJECT_DIR, 'VioletCounter.csproj');
const SOURCE = path.join(PROJECT_DIR, 'Program.cs');
const BUILD_DIR = path.join(PROJECT_DIR, 'bin', 'Release', 'net8.0-windows', 'win-x64');
const DEST_DIR = path.join(ROOT, 'server', 'bin');
const DEST_EXE = path.join(DEST_DIR, 'VioletCounter.exe');

function newestSourceTime() {
  let newest = 0;
  for (const file of [PROJECT, SOURCE]) {
    try { newest = Math.max(newest, fs.statSync(file).mtimeMs); } catch {}
  }
  return newest;
}

if (fs.existsSync(DEST_EXE) && fs.statSync(DEST_EXE).mtimeMs >= newestSourceTime()) {
  process.exit(0);
}

function findDotnet() {
  if (process.env.DOTNET_EXE) return process.env.DOTNET_EXE;
  for (const candidate of ['dotnet.exe', 'dotnet']) {
    const probe = spawnSync(candidate, ['--version'], { encoding: 'utf8' });
    if (probe.status === 0) return candidate;
  }
  return null;
}

const dotnet = findDotnet();
if (!dotnet) {
  console.error('找不到 .NET SDK；请安装 .NET 8 SDK 或设置 DOTNET_EXE，然后运行 npm run build:counter。');
  process.exit(1);
}

console.log('构建 VioletCounter 原生性能计数器助手…');
const result = spawnSync(dotnet, [
  'build', PROJECT, '-c', 'Release', '--nologo',
], { cwd: ROOT, stdio: 'inherit' });
if (result.status !== 0) process.exit(result.status ?? 1);

fs.mkdirSync(DEST_DIR, { recursive: true });
for (const name of fs.readdirSync(BUILD_DIR)) {
  if (name.endsWith('.pdb')) continue;
  fs.copyFileSync(path.join(BUILD_DIR, name), path.join(DEST_DIR, name));
}
console.log(`已更新 ${DEST_EXE}`);
