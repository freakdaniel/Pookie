const fs = require('node:fs');
const path = require('node:path');

// Package the version that was actually published, even if the checkout has changed.
function packageVersion(publish, rid, expected) {
    const deps = JSON.parse(fs.readFileSync(path.join(publish, 'Pookie.deps.json'), 'utf8'));
    const app = Object.keys(deps.libraries).find(key => /^Pookie\/\d+\.\d+\.\d+$/.test(key));
    if (!app || !deps.runtimeTarget.name.endsWith('/' + rid)) {
        throw new Error(`Expected a Pookie publish directory for ${rid}.`);
    }
    const version = app.split('/')[1];
    if (expected !== undefined && expected !== version) throw new Error(`Expected Pookie ${expected}, found ${version}.`);
    return version;
}

if (require.main === module) console.log(packageVersion(...process.argv.slice(2)));
module.exports = { packageVersion };
