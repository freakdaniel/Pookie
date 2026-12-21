const assert = require('node:assert/strict');
const { execFileSync } = require('node:child_process');
const fs = require('node:fs');
const { tmpdir } = require('node:os');
const { join } = require('node:path');
const test = require('node:test');
const { packageVersion } = require('../scripts/package-version.cjs');

function workspace(t) {
    const dir = fs.mkdtempSync(join(tmpdir(), 'pookie-version-'));
    t.after(() => fs.rmSync(dir, { recursive: true, force: true }));
    return dir;
}

test('VersionPrefix updates the npm root and adds one Flatpak release without touching dependencies', t => {
    const dir = workspace(t);
    const props = join(dir, 'Directory.Build.props');
    const pkg = join(dir, 'package.json');
    const lock = join(dir, 'package-lock.json');
    const xml = join(dir, 'packaging/flatpak/io.github.freakdaniel.Pookie.metainfo.xml');
    fs.mkdirSync(join(dir, 'packaging/flatpak'), { recursive: true });
    fs.writeFileSync(props, '<Project><PropertyGroup><VersionPrefix>1.2.3</VersionPrefix></PropertyGroup></Project>');
    fs.writeFileSync(pkg, '{"version":"1.0.0","scripts":{"test":"a && b"}}');
    fs.writeFileSync(lock, '{"version":"1.2.3","packages":{"":{"version":"1.0.0"},"node_modules/dep":{"version":"4.5.6"}}}');
    fs.writeFileSync(xml, '<component><releases><release version="1.0.0" date="2026-01-01"/></releases></component>');
    const sync = () => execFileSync('dotnet', ['run', '--file', join(__dirname, '../scripts/sync-version.cs')], { cwd: dir });
    sync();
    assert.deepEqual(JSON.parse(fs.readFileSync(pkg)), { version: '1.2.3', scripts: { test: 'a && b' } });
    const data = JSON.parse(fs.readFileSync(lock));
    assert.equal(data.version, '1.2.3');
    assert.equal(data.packages[''].version, '1.2.3');
    assert.equal(data.packages['node_modules/dep'].version, '4.5.6');
    const releases = fs.readFileSync(xml, 'utf8');
    assert.match(releases, /release version="1\.2\.3".*release version="1\.0\.0" date="2026-01-01"/s);
    sync();
    assert.equal(fs.readFileSync(xml, 'utf8'), releases);
});

test('packaging uses the published version and rejects a different RID or release number', t => {
    const dir = workspace(t);
    fs.writeFileSync(join(dir, 'Pookie.deps.json'), JSON.stringify({
        runtimeTarget: { name: '.NETCoreApp,Version=v10.0/win-x64' },
        libraries: { 'Pookie.SoundCloud/4.5.6': {}, 'Pookie/1.2.3': {} },
    }));
    assert.equal(packageVersion(dir, 'win-x64'), '1.2.3');
    assert.throws(() => packageVersion(dir, 'linux-x64'), /linux-x64/);
    assert.throws(() => packageVersion(dir, 'win-x64', '1.2.4'), /1\.2\.4/);
});
