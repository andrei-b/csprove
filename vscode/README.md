# CSProve for VS Code

Verify C# contracts in a trusted, local folder. The extension includes the verifier. Install the .NET 8 SDK and Z3. If they are missing from PATH, set **CSProve: Dotnet Path** to the dotnet executable and **CSProve: Z3 Directory** to the folder containing Z3.

Open a single-target SDK-style project or a solution folder. Save your changes. The shield button builds and verifies the nearest project. With no C# file open, use **CSProve: Verify Project** in the Command Palette to pick a project.

- Right-click inside a method and select **CSProve: Verify Method**. Outside compiled source lines, choose an overload from the list.
- **CSProve: Find Counterexample** runs a bounded, minimized search. Check **Output > CSProve** for inputs, trace and a regression test when available. A search that finds nothing does not establish a proof.
- Use **Problems** to jump to failures. Without matching PDB locations, findings appear on the project file. Method verification preserves findings for other methods. Recheck the project after renaming or deleting methods.
- Click the status bar result for proof obligations, or use **CSProve: Clear Results** to reset diagnostics and output.

Verification builds in Release mode by default. Change **CSProve: Configuration** for Debug builds. Enable **CSProve: Verify On Save** for automatic verification when the nearest project is unambiguous. Builds can run MSBuild tasks, so only trust projects you know.

## Build from source

From the repository root with .NET 8 and Node.js installed, run

    dotnet publish Verifier/Verifier.csproj -c Release -p:UseAppHost=false -o vscode/engine
    cd vscode
    npx --yes @vscode/vsce@4.1.1 package --no-dependencies
    code --install-extension csprove-1.3.2.vsix

Run the extension host smoke test from the repository root with .NET 8 and Z3 on PATH. In Bash use

    temp=$(mktemp -d)
    code --user-data-dir "$temp/data" --extensions-dir "$temp/extensions" --disable-extensions --extensionDevelopmentPath="$PWD/vscode" --extensionTestsPath="$PWD/vscode/test/smoke.js" "$PWD"

The package includes Microsoft.CodeAnalysis and Microsoft.CodeAnalysis.CSharp (Microsoft and contributors) and Mono.Cecil (Jb Evain and contributors), distributed under the MIT license. See LICENSE for the terms.
