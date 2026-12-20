const fs = require('node:fs')
const read = file => fs.readFileSync(file, 'utf8')
const version = read('Directory.Build.props').match(/<Version>(\d+\.\d+\.\d+)<\/Version>/)?.[1]
if (!version) throw Error('Missing X.Y.Z version')
const tag = process.env.RELEASE_TAG
if (tag && tag !== 'v' + version) throw Error('Tag and Directory.Build.props disagree')

const manifest = JSON.parse(read('cli/package.json'))
const url = v => 'https://raw.githubusercontent.com/goldshoot0720/Tidegate/main/cli/tidegate-cli-' + v + '.tgz'
const readme = read('README.md')
const previous = url(manifest.version)
const install = /^(npm(?:\.cmd)? install -g [^\r\n]*?--ignore-scripts[ \t]+)(\S+)(?=[ \t]*$)/gm
const commands = [...readme.matchAll(install)]
if (commands.length !== 3 || commands.some(match => match[2] !== previous)) {
  throw Error('Expected three matching npm install URLs')
}

switch (process.argv[2]) {
  case 'current':
    console.log('version=' + manifest.version)
    console.log('package=' + previous)
    break
  case 'build':
    console.log('version=' + version)
    break
  case 'update':
    fs.writeFileSync('README.md', readme.replace(install, (_, prefix) => prefix + url(version)))
    fs.writeFileSync('cli/package.json', read('cli/package.json').replace(
      /"version":\s*"[^"]+"/, '"version": "' + version + '"'))
    break
  default:
    throw Error('Expected current, build or update')
}
