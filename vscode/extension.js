const v = require('vscode');
const fs = require('node:fs');
const path = require('node:path');
const exec = require('node:util').promisify(require('node:child_process').execFile);

async function chooseProject(uri, automatic) {
    const folder = uri && v.workspace.getWorkspaceFolder(uri);
    let projects = [];
    if (folder && uri.scheme === 'file') {
        for (let dir = path.dirname(uri.fsPath); ; dir = path.dirname(dir)) {
            projects = (await fs.promises.readdir(dir)).filter(f => /\.csproj$/i.test(f))
                .map(f => v.Uri.file(path.join(dir, f)));
            if (projects.length || !path.relative(folder.uri.fsPath, dir) || dir === path.dirname(dir)) break;
        }
    }
    if (projects.length === 1) return projects[0];
    if (automatic) return;
    if (!projects.length) projects = await v.workspace.findFiles('**/*.csproj', '**/{bin,obj,tools,node_modules}/**');
    if (!projects.length) throw Error('Open a folder containing a C# project.');
    const item = await v.window.showQuickPick(projects.map(project => ({
        label: v.workspace.asRelativePath(project), project
    })), { placeHolder: 'Choose a project to verify' });
    return item?.project;
}

async function chooseMethod(sites, editor) {
    if (!sites.length) throw Error('No contract methods found in this assembly.');
    const line = editor && editor.selection.active.line + 1;
    const here = s => editor && s.File && !path.relative(s.File, editor.document.fileName);
    const matches = sites.filter(s => here(s) && line >= s.StartLine && line <= s.EndLine);
    if (matches.length === 1) return matches[0];
    const items = sites.map(site => ({
        label: site.Method, description: site.Signature, site, local: !!here(site)
    })).sort((a, b) => Number(b.local) - Number(a.local));
    return (await v.window.showQuickPick(items, {
        placeHolder: 'Select a contract method', matchOnDescription: true
    }))?.site;
}

function runner(project, signal, output) {
    const settings = v.workspace.getConfiguration('csprove', project);
    const dotnet = settings.get('dotnetPath');
    const env = { ...process.env, DOTNET_NOLOGO: '1', DOTNET_CLI_TELEMETRY_OPTOUT: '1' };
    if (path.isAbsolute(dotnet)) env.DOTNET_ROOT = path.dirname(dotnet);
    env.PATH = [settings.get('z3Directory'), env.DOTNET_ROOT, env.PATH].filter(Boolean).join(path.delimiter);
    const root = v.workspace.getWorkspaceFolder(project).uri.fsPath;
    const buildArgs = [project.fsPath, '-nologo', '-p:Configuration=' + settings.get('configuration'),
        '-p:CSProveVerifyOnBuild=false'];
    const restore = [];
    // The source checkout can use its offline package feed.
    if (fs.existsSync(path.join(root, 'MiniRattle.sln')) && fs.existsSync(path.join(root, 'tools/packages'))) {
        env.NUGET_PACKAGES = path.join(root, 'tools/cache');
        env.DOTNET_CLI_HOME = path.join(root, 'tools/home');
        restore.push('--source', path.join(root, 'tools/packages'));
    }
    async function run(args, json = false) {
        let stdout;
        try {
            ({ stdout } = await exec(dotnet, args, {
                cwd: path.dirname(project.fsPath), env, signal, windowsHide: true,
                timeout: 300000, maxBuffer: 64 * 1024 * 1024
            }));
        } catch (e) {
            // Failed proofs and inconclusive results also carry valid JSON.
            if (!json || ![1, 2].includes(e.code) || !e.stdout?.trim()) {
                output.appendLine(e.stderr || e.stdout || e.message);
                throw Error(e.code === 'ENOENT' ? 'Check csprove.dotnetPath.' :
                    'Command failed. See CSProve output for details.');
            }
            stdout = e.stdout;
        }
        if (!json) return stdout.trim();
        try { return JSON.parse(stdout); }
        catch { output.appendLine(stdout); throw Error('Unexpected verifier output.'); }
    }
    return {
        async build() {
            await run(['build', ...buildArgs, '-v:q', ...restore]);
            const target = await run(['msbuild', ...buildArgs, '-getProperty:TargetPath']);
            if (!target || !fs.existsSync(target)) throw Error('Expected a single target assembly. Check the project target framework.');
            return target;
        },
        query: (...args) => run(args, true)
    };
}

function describe(r) {
    let text = r.Method + ' ' + r.Status + ' ' + (r.Detail || '');
    if (r.LoopHead) text += '\nHypothetical loop head ' + JSON.stringify(r.LoopHead);
    else if (r.Inputs) text += '\nInputs ' + JSON.stringify(r.Inputs);
    for (const field of ['Result', 'Expected', 'State', 'Bounds'])
        if (r[field] != null) text += '\n' + field + ' ' + JSON.stringify(r[field]);
    return text;
}

function problem(r, project) {
    const match = /^(.*)\((\d+),(\d+)\)$/.exec(r.SourceLocation);
    const uri = match && fs.existsSync(match[1]) ? v.Uri.file(match[1]) : project;
    const pos = uri === project ? new v.Position(0, 0) : new v.Position(+match[2] - 1, +match[3] - 1);
    const diagnostic = new v.Diagnostic(new v.Range(pos, pos.translate(0, 1)), describe(r),
        r.Status === 'UNKNOWN' ? v.DiagnosticSeverity.Warning : v.DiagnosticSeverity.Error);
    diagnostic.source = 'CSProve';
    diagnostic.code = ({ FAILED: 'CSP101', INVALID: 'CSP102' })[r.Status] || 'CSP103';
    return { uri, diagnostic };
}

exports.activate = context => {
    const output = v.window.createOutputChannel('CSProve');
    const diagnostics = v.languages.createDiagnosticCollection('csprove');
    const bar = v.window.createStatusBarItem(v.StatusBarAlignment.Left, 10);
    bar.command = 'csprove.showOutput';
    const results = new Map();
    function publish(project, reports, method) {
        const issues = method ? results.get(project.fsPath) || new Map() : new Map();
        for (const r of reports) {
            if (r.Status === 'PROVED') issues.delete(r.Signature);
            else issues.set(r.Signature, problem(r, project));
        }
        results.set(project.fsPath, issues);
        const groups = new Map();
        for (const entries of results.values()) for (const { uri, diagnostic } of entries.values()) {
            if (!groups.has(uri.fsPath)) groups.set(uri.fsPath, [uri, []]);
            groups.get(uri.fsPath)[1].push(diagnostic);
        }
        diagnostics.clear();
        diagnostics.set([...groups.values()]);
    }

    let current, timer;
    async function verify(action, saved) {
        clearTimeout(timer);
        const editor = v.window.activeTextEditor;
        const project = await chooseProject(saved || editor?.document.uri, !!saved);
        if (!project) return;
        const folder = v.workspace.getWorkspaceFolder(project);
        if (v.workspace.textDocuments.some(d => d.isDirty && d.languageId === 'csharp' &&
            v.workspace.getWorkspaceFolder(d.uri)?.uri.fsPath === folder.uri.fsPath)) {
            if (!saved) v.window.showWarningMessage('Save your C# changes before verifying.');
            return;
        }
        current?.abort();
        const controller = current = new AbortController();
        const signal = controller.signal;
        const name = path.basename(project.fsPath);
        bar.text = '$(sync~spin) CSProve ' + name;
        bar.show();
        output.appendLine('\n' + action + ' - ' + project.fsPath);
        return v.window.withProgress({
            location: saved ? v.ProgressLocation.Window : v.ProgressLocation.Notification,
            cancellable: !saved, title: 'CSProve ' + name
        }, async (progress, token) => {
            const listener = token.onCancellationRequested(() => controller.abort());
            try {
                const cli = runner(project, signal, output);
                progress.report({ message: 'Building' });
                const assembly = await cli.build();
                const args = [context.asAbsolutePath('engine/Verifier.dll'), assembly];
                let method;
                if (action !== 'verifyProject') {
                    method = await chooseMethod(await cli.query(...args, '--list-methods'), editor);
                    if (!method || signal.aborted) return;
                    args.push('--method', method.Signature);
                }
                progress.report({ message: method?.Method || 'Verifying contracts' });
                if (action === 'findCounterexample') {
                    const witness = await cli.query(...args, '--find', '--minimize', '--json');
                    if (signal.aborted) return;
                    output.appendLine(describe(witness));
                    for (const step of witness.Trace || []) output.appendLine(step.Location + ' ' + JSON.stringify(step.Values));
                    if (witness.RegressionTest) output.appendLine(witness.RegressionTest);
                    output.show(true);
                    bar.text = 'CSProve ' + witness.Status;
                    return witness;
                }
                const reports = await cli.query(...args, '--json');
                if (signal.aborted) return;
                publish(project, reports, method);
                for (const r of reports) {
                    output.appendLine(describe(r));
                    for (const [i, obligation] of (r.Obligations || []).entries())
                        output.appendLine('  ' + (i + 1) + '. ' + obligation);
                }
                const count = reports.filter(r => r.Status === 'PROVED').length;
                bar.text = reports.length ? 'CSProve ' + count + '/' + reports.length + ' proved' : 'CSProve no contracts';
                output.appendLine(bar.text);
                if (!saved && (!reports.length || method)) output.show(true);
                return reports;
            } catch (e) {
                if (!signal.aborted) {
                    bar.text = '$(warning) CSProve failed';
                    output.appendLine(e.message);
                    if (!saved) { output.show(true); v.window.showErrorMessage('CSProve - ' + e.message); }
                }
            } finally {
                listener.dispose();
                if (current === controller) {
                    current = undefined;
                    if (bar.text.startsWith('$(sync')) bar.hide();
                }
            }
        });
    }
    function start(...args) {
        return verify(...args).catch(e => v.window.showErrorMessage('CSProve - ' + e.message));
    }
    function clear() {
        clearTimeout(timer);
        current?.abort();
        results.clear();
        diagnostics.clear();
        bar.hide();
        output.clear();
    }
    const register = (id, fn) => context.subscriptions.push(v.commands.registerCommand('csprove.' + id, fn));
    for (const id of ['verifyProject', 'verifyMethod', 'findCounterexample']) register(id, () => start(id));
    register('showOutput', () => output.show(true));
    register('clear', clear);
    context.subscriptions.push(output, diagnostics, bar, v.workspace.onDidSaveTextDocument(doc => {
        if (doc.languageId !== 'csharp' || !v.workspace.getConfiguration('csprove', doc.uri).get('verifyOnSave')) return;
        clearTimeout(timer);
        timer = setTimeout(() => start('verifyProject', doc.uri), 600);
    }), { dispose() { clearTimeout(timer); current?.abort(); } });
};
