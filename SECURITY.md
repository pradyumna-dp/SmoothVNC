# Security Policy

## Supported versions
Only the latest release gets security fixes.

## Reporting a vulnerability
Please **don't** open a public issue. Report it privately through
[GitHub security advisories](https://github.com/pradyumna-dp/smoothvnc/security/advisories/new).
You should get a reply within a few days.

## Things to know
- VNC encrypts your login (Apple ARD authentication uses Diffie-Hellman + AES), but **not** the screen or
  keystrokes afterwards. Over the internet, use an SSH tunnel or VPN.
- A saved password is encrypted with Windows DPAPI, so only your Windows account on that PC can read it.
- SmoothVNC makes no network connections other than to the server you enter.
