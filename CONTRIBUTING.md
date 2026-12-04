# Contributing to SmoothVNC

Thanks for helping! Bug reports, ideas and pull requests are all welcome.

## Reporting bugs
Open an [issue](https://github.com/pradyumna-dp/smoothvnc/issues/new/choose) and include:
- your SmoothVNC version (Help → About),
- your Windows version,
- what you connect to (for example "macOS 15.6 Screen Sharing on a Scaleway Mac mini").

Please remove IP addresses, usernames and passwords from screenshots and logs.

## Making changes
1. Fork the repo and create a branch: `git checkout -b fix/scroll-speed`.
2. Keep the code compatible with **C# 7 and .NET Framework 4.8**, because the release is built with Mono's `mcs`.
   That means no `switch` expressions, no `using var`, no records and no target-typed `new()`.
3. Don't add NuGet dependencies. The app is one exe on purpose.
4. Run the tests: `./tests/run-tests.sh` (see the README for the packages it needs).
5. Build: `./scripts/build.sh`, and if you can, try the result on Windows.
6. Add a line under an "Unreleased" heading in `CHANGELOG.md`.
7. Open a pull request describing what changed and how you tested it.

## Code style
- 4-space indentation, braces on their own line (see `.editorconfig`).
- Each source file starts with the short license header used in the other files.
- Protocol code (`RfbClient.cs`, `Inflater.cs`) must not depend on Windows Forms, so the tests can run on Linux.

## Releasing (maintainers)
1. Update the version in `src/SmoothVNC/Properties/AssemblyInfo.cs` (all three attributes) and in `CHANGELOG.md`.
2. Commit, then tag and push: `git tag v1.1.0 && git push origin v1.1.0`.
3. The **Release** workflow builds the installer and portable zip and publishes the GitHub release.

By contributing, you agree that your contributions are licensed under the [MIT License](LICENSE).
