#!/usr/bin/env node
const { spawnSync } = require('node:child_process')
const path = require('node:path')

const binary = {
  'darwin-arm64': 'tidegate',
  'win32-x64': 'tidegate.exe'
}[`${process.platform}-${process.arch}`]

if (!binary) {
  console.error('Tidegate requires macOS arm64 or Windows x64.')
  process.exit(1)
}

// The child shares the terminal and handles Ctrl+C to release active limits.
process.on('SIGINT', () => {})
const result = spawnSync(path.join(__dirname, binary), process.argv.slice(2), {
  stdio: 'inherit'
})
if (result.error) console.error(result.error.message)
process.exitCode = result.status ?? (result.signal === 'SIGINT' ? 130 : 1)
