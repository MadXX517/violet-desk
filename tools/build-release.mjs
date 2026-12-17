#!/usr/bin/env node
// Builds the self-contained Windows installer:
//   dist/VioletDesk-Setup.exe  (installer + compressed payload, requires UAC)
//   dist/VioletDeskUninstall.exe
//
// The installed programs never start powershell.exe. Build-time tooling needs
// the .NET 8 SDK, Node.js 20+, Windows tar.exe, and the .NET Framework 4.x
// compiler that ships with Windows 10/11.

import { spawnSync } from 'node:child_process';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const HERE = path.dirname(fileURLToPath(import.meta.url));
const ROOT = path.resolve(HERE, '..');
const BUILD = path.join(ROOT, '.build');
const PUBLISH = path.join(BUILD, 'publish');
const STAGING = path.join(BUILD, 'staging');
const DIST = path.join(ROOT, 'dist');
const PAYLOAD = path.join(BUILD, 'payload.zip');
const VERSION = JSON.parse(fs.readFileSync(path.join(ROOT, 'package.json'), 'utf8')).version;

function log(message) {
  console.log(`\n== ${message}`);
}

function run(exe, args, options = {}) {
  const result = spawnSync(exe, args, {
    cwd: options.cwd ?? ROOT,
    stdio: options.quiet ? ['ignore', 'pipe', 'pipe'] : 'inherit',
    encoding: 'utf8',
  });
  if (result.error) throw result.error;
  if (result.status !== 0) {
    const detail = options.quiet ? `\n${result.stdout ?? ''}\n${result.stderr ?? ''}` : '';
    throw new Error(`${exe} exited with ${result.status}: ${args.join(' ')}${detail}`);
  }
  return result;
}

function findDotnet() {
  if (process.env.DOTNET_EXE) return process.env.DOTNET_EXE;
  for (const candidate of ['dotnet.exe', 'dotnet']) {
    const probe = spawnSync(candidate, ['--version'], { encoding: 'utf8' });
    if (probe.status === 0) return candidate;
  }
  throw new Error('找不到 .NET SDK。请安装 .NET 8 SDK 或设置 DOTNET_EXE。');
}

function findCsc() {
  if (process.env.CSC_EXE) return process.env.CSC_EXE;
  const candidates = [
    'C:\\Windows\\Microsoft.NET\\Framework64\\v4.0.30319\\csc.exe',
    'C:\\Windows\\Microsoft.NET\\Framework\\v4.0.30319\\csc.exe',
  ];
  for (const candidate of candidates) {
    if (fs.existsSync(candidate)) return candidate;
  }
  throw new Error('找不到 .NET Framework 4.x 的 csc.exe（Windows 10/11 自带）。');
}

function publish(dotnet, project, name) {
  const out = path.join(PUBLISH, name);
  const artifacts = path.join(BUILD, 'artifacts', name);
  log(`publish ${name} (self-contained win-x64 single file)`);
  run(dotnet, [
    'publish', project,
    '-c', 'Release',
    '-r', 'win-x64',
    '--self-contained', 'true',
    '--nologo',
    '--artifacts-path', artifacts,
    '-o', out,
    '-p:PublishSingleFile=true',
    '-p:IncludeNativeLibrariesForSelfExtract=true',
    '-p:DebugType=None',
    '-p:DebugSymbols=false',
  ]);
  return out;
}

function copyFile(source, destination) {
  fs.mkdirSync(path.dirname(destination), { recursive: true });
  fs.copyFileSync(source, destination);
}

function copyDir(source, destination) {
  fs.mkdirSync(destination, { recursive: true });
  for (const entry of fs.readdirSync(source, { withFileTypes: true })) {
    const from = path.join(source, entry.name);
    const to = path.join(destination, entry.name);
    if (entry.isDirectory()) copyDir(from, to);
    else copyFile(from, to);
  }
}

function cscArgs(output, extra) {
  return [
    '/nologo',
    '/target:winexe',
    '/platform:x64',
    '/optimize+',
    '/codepage:65001',
    `/win32manifest:${path.join(ROOT, 'installer', 'app.manifest')}`,
    '/r:System.dll',
    '/r:System.Core.dll',
    '/r:System.Security.dll',
    '/r:System.Windows.Forms.dll',
    '/r:System.Drawing.dll',
    '/r:System.IO.Compression.dll',
    `/out:${output}`,
    ...extra,
  ];
}

function main() {
  const dotnet = findDotnet();
  const csc = findCsc();

  fs.rmSync(PUBLISH, { recursive: true, force: true });
  fs.rmSync(STAGING, { recursive: true, force: true });
  fs.mkdirSync(STAGING, { recursive: true });
  fs.mkdirSync(DIST, { recursive: true });

  const dockOut = publish(dotnet, path.join(ROOT, 'dock-cs', 'VioletDock.csproj'), 'dock');
  const hudOut = publish(dotnet, path.join(ROOT, 'hud-cs', 'VioletHud.csproj'), 'hud');
  const counterOut = publish(dotnet, path.join(ROOT, 'tools', 'VioletCounter', 'VioletCounter.csproj'), 'counter');

  log('assemble staging');
  copyFile(path.join(dockOut, 'VioletDock.exe'), path.join(STAGING, 'dock', 'VioletDock.exe'));
  copyFile(path.join(hudOut, 'VioletHud.exe'), path.join(STAGING, 'hud', 'VioletHud.exe'));
  copyFile(path.join(counterOut, 'VioletCounter.exe'), path.join(STAGING, 'hud', 'counter', 'VioletCounter.exe'));

  // Portable Node.js so the HUD does not depend on a machine-wide Node install.
  const nodeExe = process.execPath;
  copyFile(nodeExe, path.join(STAGING, 'hud', 'node', 'node.exe'));
  const nodeLicense = path.join(path.dirname(nodeExe), 'LICENSE');
  if (fs.existsSync(nodeLicense)) {
    copyFile(nodeLicense, path.join(STAGING, 'hud', 'node', 'LICENSE'));
  }

  for (const file of ['index.mjs', 'collectors.mjs', 'proxy.mjs', 'state.mjs', 'power-profiles.mjs']) {
    copyFile(path.join(ROOT, 'server', file), path.join(STAGING, 'hud', 'server', file));
  }
  copyFile(path.join(ROOT, 'config.example.json'), path.join(STAGING, 'hud', 'config.json'));
  copyDir(path.join(ROOT, 'wallpaper'), path.join(STAGING, 'hud', 'wallpaper'));

  // Keep licence texts alongside the binaries in every installed copy.
  for (const [name, target] of [
    ['LICENSE', ['hud', 'LICENSE.txt']],
    ['LICENSE', ['dock', 'LICENSE.txt']],
    ['THIRD_PARTY_NOTICES.md', ['hud', 'THIRD_PARTY_NOTICES.md']],
    ['THIRD_PARTY_NOTICES.md', ['dock', 'THIRD_PARTY_NOTICES.md']],
  ]) {
    const source = path.join(ROOT, name);
    if (fs.existsSync(source)) copyFile(source, path.join(STAGING, ...target));
  }
  const licensesDir = path.join(ROOT, 'licenses');
  if (fs.existsSync(licensesDir)) {
    copyDir(licensesDir, path.join(STAGING, 'hud', 'licenses'));
    copyDir(licensesDir, path.join(STAGING, 'dock', 'licenses'));
  }

  log('create payload.zip');
  fs.rmSync(PAYLOAD, { force: true });
  run('tar.exe', ['-a', '-c', '-f', PAYLOAD, '-C', STAGING, 'hud', 'dock']);

  const installerSource = path.join(ROOT, 'installer', 'Program.cs');
  const uninstaller = path.join(DIST, 'VioletDeskUninstall.exe');
  log('compile uninstaller');
  run(csc, cscArgs(uninstaller, ['/define:UNINSTALLER', installerSource]));

  const setup = path.join(DIST, 'VioletDesk-Setup.exe');
  log(`compile installer v${VERSION} (embedded payload + uninstaller)`);
  run(csc, cscArgs(setup, [
    `/resource:${PAYLOAD},VioletSetup.payload.zip`,
    `/resource:${uninstaller},VioletSetup.uninstaller.exe`,
    installerSource,
  ]));

  const setupMb = (fs.statSync(setup).size / 1048576).toFixed(1);
  const payloadMb = (fs.statSync(PAYLOAD).size / 1048576).toFixed(1);
  console.log(`\nDone: ${setup} (${setupMb} MB, payload ${payloadMb} MB)`);
  console.log(`Uninstaller: ${uninstaller}`);
}

main();
