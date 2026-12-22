const v = require('vscode');
const assert = require('node:assert/strict');

exports.run = async () => {
    const run = name => v.commands.executeCommand('csprove.' + name);
    const uri = v.Uri.joinPath(v.workspace.workspaceFolders[0].uri, 'Samples', 'Everyday.cs');
    const editor = await v.window.showTextDocument(uri);
    const issues = () => v.languages.getDiagnostics(uri).filter(d => d.source === 'CSProve');
    const select = line => { editor.selection = new v.Selection(line, 0, line, 0); };
    assert.equal(v.workspace.getConfiguration('csprove').get('verifyOnSave'), false);
    select(8);
    const [broken] = await run('verifyMethod');
    assert.equal(broken.Status, 'FAILED');
    assert.equal(issues()[0].range.start.line, 8);
    assert.equal(issues()[0].code, 'CSP101');
    const witness = await run('findCounterexample');
    assert.equal(witness.Status, 'FOUND');
    assert.equal(witness.Inputs.subtotal, 5000);
    select(12);
    const [fixed] = await run('verifyMethod');
    assert.equal(fixed.Status, 'PROVED');
    assert.equal(issues().length, 1);
    const reports = await run('verifyProject');
    assert.ok(reports.some(r => r.Method === 'Everyday.Shipping' && r.Status === 'PROVED'));
    assert.ok(issues().length > 1);
    const batch = v.Uri.joinPath(v.workspace.workspaceFolders[0].uri, 'VSCodeDemo', 'BatchPricing.cs');
    await v.window.showTextDocument(batch);
    const demo = await run('verifyProject');
    for (const name of ['ApplyLimits', 'LargestDeviation'])
        assert.equal(demo.find(r => r.Method === 'BatchPricing.' + name)?.Status, 'PROVED');
    await run('clear');
    assert.equal(issues().length, 0);
    console.log('CSProve smoke passed for ' + reports.length + ' methods');
};
