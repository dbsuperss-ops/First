# Product

<!-- impeccable:product-schema 1 -->

## Platform

web

## Stack
Avalonia 11.3.12 on .NET 10, MVVM (CommunityToolkit.Mvvm). Windows x64 desktop app, single-file self-contained build. The `web` platform value is the closest fit Impeccable offers; this is not a browser product.

## Users
Everyday Windows users who want to reclaim disk space and tidy their folders. They are not file-system experts and worry about deleting something they need, so they depend on confirmation dialogs, the staging area (보관함), and undo.

## Product Purpose
Filewitch finds duplicate files by hash, sorts files by user-defined rules (Organize), and flags tidy-up candidates as "safe to delete / needs review / keep" (Tidy). Success is a cleaner disk without any file lost by mistake.

## Positioning
Safety before speed: deletion goes to a same-drive staging area by default, every destructive action passes a plan-summary confirmation, and results are logged and reversible. Content is never uploaded; external judges (Jev, agy CLI, Anthropic API) see only path, name, size, and date, and only after the user consents and clicks.

## Operating Context
Windows desktop. Long scans over local, network, SSD and HDD volumes; thousands of result groups; batch actions on up to 5,000 items at a time. Per-user data lives in `%AppData%\DupeFinderPro`. The product name is Filewitch; code, project, and executable keep the former name DupeFinderPro.

## Capabilities and Constraints
- Duplicate detection: size, partial hash, then full SHA-256.
- Organize: scenario rules and folder watching; auto-run is off by default.
- Tidy: rule-based classification, with optional external judgement on request.
- Keeper recommendation for ambiguous duplicate groups, applied only when the user presses the recommend button.
- Protections: reference folders are never deleted from, program files, repositories, package and system folders are skipped.
- Interface language is Korean.

## Brand Commitments
- The shipped Terminal theme ("Hallmark Terminal", recorded in DESIGN.md) is confirmed and must be preserved: near-black green ground, one phosphor green, square corners, no shadows, witch sprite and dot progress indicator, witch icon. README and docs/redesign/colors.json still describe the older Werkstatt theme; they are out of date.
- Fonts: all monospace and bundled. FW Mono Text and FW Mono Display (Martian Mono based) for Latin, D2Coding for Korean.
- Plain, easy Korean wording. Button names stay simple.

## Evidence on Hand
README.md (version history, feature list), docs/screen-inventory.md, docs/redesign/ (mockups, screens, colors.json, HANDOFF.md). No customer testimonials or usage metrics exist; do not invent any.

## Product Principles
1. Safety over speed: nothing destructive without a clear plan and a way back.
2. Design never weakens a protective flow. Confirmations, staging, and undo stay intact.
3. Plain Korean first; technical terms only where the user needs them.
4. Show the judgement and the reason, and let the user decide.
5. Keep the Terminal world consistent across every screen.

## Accessibility & Inclusion
No required standard has been set yet. Treat as undecided.
