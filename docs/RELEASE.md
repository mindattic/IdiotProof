---
layer: release
status: living
---
# IdiotProof — Release charter

> The one finish line this repo is working toward. Every open ticket in this repo sits under one of the epics
> below, and every epic is part of the milestone. Work that does not fit is out of scope until this milestone is
> reached (owner, 2026-11-27, MAT-T319).

## 1. What this is
IdiotProof turns a plain-English trade idea into a DSL strategy that the Monitor, running 24/7 inside the
IdiotProof Hub, evaluates against live Alpaca data and fires only through three gates (conditions, LLM voter panel,
Risk Guardian); the owner drives it through the `idiotproof` CLI and MCP server. Its flagship flow is the premarket
Gapper ([BIBLE §1](BIBLE.md)).

## 2. The milestone: IdiotProof Gapper paper arming {#milestone}
- **Milestone:** MS-25, "IdiotProof Gapper paper arming"
- **Published means:** an internal tool on this machine. The Hub, Cli and Mcp exes are deployed to
  `R:\MindAttic\Apps\IdiotProof\{Debug,Release}` by `run.ps1`, run against local SQL Server / LocalDB, and are
  not hosted anywhere else.
- **The natural stopping point:** the gapper study's surviving formation rule arms Gapper strategies on Paper by
  itself, catalysts are classified by the LLM queue within a budget, and a 20-trading-day paper shadow report
  compares the live formation snapshots against the backtest features, ending in a written go / no-go. That is
  the gate the BIBLE already sets before any Live BrokerMode is offered, so it closes the gapper program's loop
  (study → rule → paper arming → evidence) without opening Live trading, options automation or new research arcs.
  The bounded research that feeds it (the missed-month backfill and one cause-and-effect report) finishes with it.

## 3. Done when (acceptance checks)
Each line is also a `tickets milestone check` (build | exists | harness | signoff).
1. build — `IdiotProof.slnx` builds clean on main.
2. exists — `R:\MindAttic\Apps\IdiotProof\Release\Hub\idiotproof-hub.exe` (deployed by `run.ps1 -Redeploy`), and
   nothing in the repo names `C:\Apps\IdiotProof` or the deleted Azure SQL server.
3. exists — the paper-shadow report and its go / no-go verdict under `docs/research/`.
4. signoff — the owner watches a trading day where the formation rule arms Gapper strategies on Paper from the
   R: Hub and the journal records them.

## 4. Epics, in priority order
| Priority | Epic (ticket) | What it delivers | Features |
|---|---|---|---|
| 900 | IP-T656 Formation arming on paper | The study's rule arms paper Gappers, catalysts classified, 20-day shadow verdict | IP-T659 Formation trigger arming (990), IP-T660 Catalyst classification (980), IP-T661 Paper shadow verdict (970) |
| 800 | IP-T657 Runs locally, reliably | Hub on local SQL, deployed from R:, reliable | IP-T662 Local SQL defaults (890), IP-T663 R: deploy and run menu (880), IP-T664 Hub reliability (870) |
| 700 | IP-T658 Gapper causes understood | The missed month backfilled and one bounded cause-and-effect report, then the milestone sign-off | IP-T665 History backfill (790), IP-T666 Cause-and-effect report (780), IP-T743 Polish and release MS-25 (770) |

The milestones after this one, in build order, are in [SPEC.md §7](SPEC.md): MS-118 (1.1 Execution fidelity), MS-120
(1.2 Live gappers and options) and MS-121 (2.0 Adaptive strategies, the finished product).

## 5. Out of scope (not before this milestone)
Deferred to later milestones in [SPEC.md §7](SPEC.md):
- **Live BrokerMode for formation gappers and the gapper short leg** — MS-120, only after the paper shadow says go.
- **Fill reconciliation, order states as rows, shorts on a real paper account, authoring debts** — MS-118.
- **Options phase 2** — MS-120. **Adaptive auto-strategy generation (Epic S)** — MS-121.

Never in the product (permanent; [SPEC.md §2.2](SPEC.md)): hosting on a server, multi-broker adapters, a paid
fundamentals vendor in the trading path, a Roslyn parser, a web or desktop UI, open-ended research loops (new
amendments, whole-universe paper sweeps). Real bugs are filed one at a time as fix tickets, never by repo-wide hunts.

## 6. Current verified state
- Hub, CLI and MCP over one reflected operation catalog, TransactionGateway and Live confirm codes (Epic W,
  BIBLE §6).
- Gapper arm/tune/replay, radar, momentum-arm, daily retire job (45800636), strategy kinds (d4ebd087).
- Exit and entry hardening from the 2026-11-18/19 paper runs: outlier-print stops (df21cf87), unfilled entry
  cancel (f6eca989), exit rest minimum (7b157450), pre-open SellBy exits (008e28c3, b4f8d7bf).
- Formation recorder and TOD deciles (04392f84); move-start (m0) watch-only shadow, alert and journal hit rates
  (a60c22a8, IP-T628); after-hours radar sign with its pre-registered forward test (75215fc7, IP-T501).
- Gapper study amendments 09–15 registered and run; splits pull fixes (5b8785b0, 769eebf5).
- Data is on local SQL (user env `ConnectionStrings__IdiotProof*`), but the code default in
  `IdiotProof.Core/Hosting/CloudDatabases.cs` and the README/BIBLE still name the deleted Azure server.

## 7. Decision record
- 2026-11-27 — charter drafted from README/BIBLE/docs/tickets; Legion vote: **Approve**, plurality quorum, 7 of 9 (strength 0.78). Dissent: one voter wanted IP-T647 (fundamentals vendor) kept as core; another flagged the Azure SQL code default, which IP-T667 already fixes. No revision applied.
- Triage: 22 open → done 5 (IP-T628 + children IP-T637/638/639 in a60c22a8, IP-T501 in 75215fc7), duplicate 0, wont-do 8 (IP-T548, IP-T647, IP-T648, Hetzner IP-T649/650/651, containers IP-T447/632), kept 9; new tasks 3 (IP-T667 local SQL defaults, IP-T668 docs, IP-T669 shadow verdict). IP-T652/653/654 also stay under the cross-repo MAT-T293 / MAT-T261 trees.
- 2026-11-30 — MAT-T360 consolidation (MAT-T376): 10 open → done 0, superseded 0, wont-do 0, kept 10; spec: built 45,
  active 11, next milestones 17 stories (MS-118, MS-120, MS-121). One mis-filed feature (IP-T738) closed wont-do.
