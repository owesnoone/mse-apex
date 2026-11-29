# How a stop can fire and not close the position

> Found 2026-08-21 by asking why the model and the account disagree about whether a trade stopped on
> 10% of trades. Nine of those ten disagreements are ordinary data resolution. The tenth is this.

## The observed case

`RVNUSDT`, SHORT, stop 1600 bps. The account's own excursion tracker recorded **maxAdverseBps
1812.8** — 213 bps past its own stop — and the trade closed **48.2 hours later at hold-expiry**, for
−$1.22. Its execution log holds **twelve consecutive `EXIT_PLACE_FAILED` events**, every one:

```
TRANSPORT_FAILURE:{"code":-5022,"msg":"Due to the order could not be executed as maker,
the Post Only order will be rejected. The order will not be recorded in the order history"}
```

## The mechanism, stated exactly

1. Price crosses the stop. `EdgeLedger.ShouldClose` returns `stopped = true`.
2. The exit is placed as a **post-only maker** order. The market is moving — that is why the stop
   fired — so the order would cross the book, and Binance rejects it with **−5022**.
3. The reprice loop retries. Each retry re-runs `ShouldClose` against the current price.
4. Price retraces inside the stop. `stopped` is now **false**.
5. `StopExitTakerFallbackPolicy.ShouldEscalateToTaker(isConfirmedStop, ...)` returns false on its
   first line: `if (!isConfirmedStop) return false;`

The escape hatch closes while the exit is still pending and unfilled. The position that reached its
risk limit keeps running, on a maker-only exit, until the price comes back or the hold expires.

Two further conditions narrow the hatch in the same direction:

* it needs `exitRepriceCount >= 2` first — about four minutes of patient maker attempts;
* it needs `spreadBps <= MaxSpreadBpsForTakerFallback`. That guard is right in itself — market-ordering
  into a blown-out book is its own way to lose — but it means the escalation is least available in
  precisely the move that most needs it.

## Measured scope, and why the number understates it

Of **117 closed trades** for this edge, **3 breached their stop without closing as a stop**:

| symbol | close reason | maxAdverse | stop | realized | hold |
|---|---|---|---|---|---|
| HFTUSDT | phantom-position-evicted | 3725 | 1600 | $0.00 | 34.9h |
| **RVNUSDT** | **hold-expiry** | **1813** | **1600** | **−$1.22** | **48.2h** |
| TSTUSDT | phantom-position-evicted | 1790 | 1600 | $0.00 | 41.8h |

Two are phantom evictions — the exchange position was already closed and the ledger was tracking a
ghost, which is a different defect and one already fixed. **One is real, and it cost $1.22.**

That figure is small because the price came back. Nothing in the mechanism guarantees that it will.
The stop is the only bound on a single position's loss, and this is a path where the bound stops
applying while the position is still open. **Low observed frequency, unbounded tail.**

## What is NOT wrong

* **The taker fallback is not broken.** It shows 9 successes against 84 failures, which reads badly
  until the dates are checked: every one of the 84 is `−2022 ReduceOnly Order is rejected`, all on
  2026-08-03/04, all on ZILUSDT and CFXUSDT — the two symbols named in the phantom-position fix that
  landed 2026-08-04. It was being asked to reduce positions that no longer existed. **Zero failures
  since.**
* **`ClampMakerPriceForPostOnly` is doing its job.** −5022 rejections happen anyway because the book
  moves between the clamp and the placement. That is a race, not a missing guard.
* **Exit placement failures are mostly self-correcting.** Of 242, the reprice-count distribution
  decays fast — 72 at count 0, 47 at 1, 29 at 2, 19 at 3 — so most positions do get out on a later
  attempt. RVNUSDT reaching twelve is the tail, not the norm.

## The ordinary path is fine, and that is the argument

A maker-only exit could plausibly have been a problem everywhere, not just on stops — a rejected
post-only exit delays any close, and a delayed close keeps paying carry. Measured across the 90
hold-expiry closes:

| overshoot past the configured 48h | |
|---|---|
| median | **+3 minutes** |
| p90 | +16 minutes |
| max | +55 minutes |
| more than 30 min late | 1 of 90 |
| cost in extra carry | **~0.1 bps per trade** |

So the reprice loop clears a −5022 within minutes whenever the market is not running, and the
maker-only exit costs essentially nothing on the ordinary path. That is not a reassurance, it is the
point: **the exit mechanism works exactly when it does not matter and fails exactly when it does.**
A stop fires because the price is moving fast; a post-only order is rejected because the price is
moving fast. The two conditions are the same condition.

## FIXED 2026-08-21, and the mechanism was worse than this document first said

Re-read of the exit pass shows the stop is not merely stripped of its escalation right — **its exit
is withdrawn.** Section A cancels a stale exit and sets `ExitPending = false`, then falls through to
section B, which is `if (!ShouldClose(...)) continue;`. So a stop that fired, whose post-only exit was
rejected −5022, and whose price then retraced, ends the cycle with **no exit order at all**. It is not
a lost escape hatch. The stop is cancelled and the position goes back to being ordinarily open.

**The first version of this document argued against latching and was wrong.** It said a recovered
position would be "market-ordered out at a loss it no longer has". Exiting a recovered position
*realises* the recovery; it does not manufacture a loss. That objection is withdrawn.

The fix is a latch on the position, `EdgePosition.StopLatched`:

* set once, at the moment a stop actually places an exit — `if (stopped) p.StopLatched = true;`
  beside the existing `p.ExitStopped = stopped`, so it records having ACTED on a stop rather than
  having merely evaluated one;
* honoured at the top of `ShouldClose`: a latched position closes, with `stopped = true`, whatever
  the current price says;
* never cleared while the position lives, and absent from older ledgers where `false` is the correct
  default.

`stopped = true` matters as much as the close itself: `ExitReason` is set from that bool, and
`StopExitTakerFallbackPolicy` refuses to escalate anything that is not a confirmed stop. So the latch
fixes the cancellation and the escalation in one change — a fired stop now keeps trying, and after two
failed maker attempts it may go taker, which is what the fallback was built for.

**The earlier proposal, `stopped || (p.ExitPending && p.ExitStopped)`, would have done nothing at
all.** `ExitPending` is set to `false` in section A before the policy is ever consulted, so that
conjunction is false exactly when it was supposed to fire. Worth recording: it reads correct and is
inert.

Mutation-proven. Deleting the latch check from `ShouldClose` fails
`EdgeLedgerLifecycleTZ` on a position latched at price 100 against a 300 bps stop with 2 of 6
intervals elapsed — every ordinary reason to close absent, and the same call proven to return false
unlatched two assertions earlier.

## Reproducing the scope figure

The measurement above and this file. The three-in-117 figure is
reproducible from `runtime/live/mainnet/closed_trades.jsonl` by comparing `maxAdverseBps` against
`stopBps` for any trade whose `closeReason` is not `stop`.
