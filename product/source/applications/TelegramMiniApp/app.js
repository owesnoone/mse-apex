// APEX Telegram Mini App Client Logic (Enhanced Timeframe Switcher & Real Balance)

document.addEventListener('DOMContentLoaded', () => {
    if (window.Telegram && window.Telegram.WebApp) {
        const tg = window.Telegram.WebApp;
        tg.ready();
        tg.expand();
        tg.setHeaderColor('#0b0e11');
        tg.setBackgroundColor('#0b0e11');
    }

    const SNAPSHOT_URL = 'telegram_snapshot.json';
    let currentData = null;
    let selectedTf = '24h';

    // Initialize Timeframe Buttons
    document.querySelectorAll('.tf-btn').forEach(btn => {
        btn.addEventListener('click', (e) => {
            document.querySelectorAll('.tf-btn').forEach(b => b.classList.remove('active'));
            btn.classList.add('active');
            selectedTf = btn.getAttribute('data-tf');
            renderData();
        });
    });

    function fmtUsd(n) {
        const v = parseFloat(n || 0);
        return (v >= 0 ? '+' : '') + '$' + v.toFixed(2);
    }

    function fmtPct(n) {
        const v = parseFloat(n || 0);
        return (v >= 0 ? '+' : '') + v.toFixed(2) + '%';
    }

    function fetchSnapshot() {
        fetch(SNAPSHOT_URL + '?t=' + Date.now(), { cache: 'no-store' })
            .then(res => res.json())
            .then(data => {
                currentData = data;
                renderData();
            })
            .catch(err => {
                console.error('Error fetching snapshot:', err);
            });
    }

    function renderData() {
        if (!currentData) return;

        const ab = currentData.accountBalance || {};
        const fh = currentData.fundingHarvest || {};
        const sys = currentData.systemStatus || {};

        // 1. Account Equity -- 0 (not a remembered dollar figure) until the real snapshot field
        // overwrites it; a stale hardcoded balance is worse than an honest "$0.00" on a live-money
        // dashboard while the snapshot is still loading or briefly unavailable.
        const marginBal = ab.marginBalanceUsdt || 0;
        const unrealized = ab.unrealizedPnlUsdt || 0;
        const walletBal = ab.walletBalanceUsdt || (marginBal - unrealized);
        const availBal = ab.availableBalanceUsdt || 0;
        const lockedBal = ab.lockedMarginUsdt || 0;

        document.getElementById('margin-balance').textContent = '$' + marginBal.toFixed(2) + ' USDT';
        document.getElementById('unrealized-pnl').textContent = fmtUsd(unrealized) + ' USDT';
        document.getElementById('wallet-balance').textContent = '$' + walletBal.toFixed(2);
        document.getElementById('available-balance').textContent = '$' + availBal.toFixed(2);
        document.getElementById('locked-margin').textContent = '$' + lockedBal.toFixed(2);

        // 2. Timeframe PnL Switching (24h, 7d, 30d, all)
        let pnlUsdt = 0;
        let pnlPct = 0;
        if (selectedTf === '7d') {
            pnlUsdt = ab.pnl7dUsdt || 0;
            pnlPct = ab.pnl7dPct || 0;
        } else if (selectedTf === '30d') {
            pnlUsdt = ab.pnl30dUsdt || 0;
            pnlPct = ab.pnl30dPct || 0;
        } else if (selectedTf === 'all') {
            pnlUsdt = ab.pnlAllUsdt || 0;
            pnlPct = ab.pnlAllPct || 0;
        } else {
            pnlUsdt = ab.pnl24hUsdt || 0;
            pnlPct = ab.pnl24hPct || 0;
        }

        const pnlEl = document.getElementById('period-pnl');
        pnlEl.textContent = fmtUsd(pnlUsdt) + ' (' + fmtPct(pnlPct) + ')';
        pnlEl.className = 'stat-val ' + (pnlUsdt >= 0 ? 'positive' : 'negative');

        // 3. Open Positions
        const openPos = fh.open || [];
        document.getElementById('open-count').textContent = openPos.length + ' позиций';
        document.getElementById('pos-badge').textContent = openPos.length + ' активных';

        const posList = document.getElementById('positions-list');
        posList.innerHTML = '';

        if (openPos.length === 0) {
            posList.innerHTML = '<div class="empty-note">Нет активных открытых позиций</div>';
        } else {
            openPos.forEach(p => {
                const card = document.createElement('div');
                card.className = 'pos-card';

                const isLong = String(p.side).toUpperCase() === 'LONG';
                const sideClass = isLong ? 'long' : 'short';

                card.innerHTML = `
                    <div class="pos-left">
                        <div class="pos-symbol">
                            <span>${p.symbol}</span>
                            <span class="pos-side ${sideClass}">${p.side}</span>
                        </div>
                        <div class="pos-detail">Вход: $${parseFloat(p.entryPrice).toFixed(4)} • Stop: ${p.stopBps || 150}bps</div>
                    </div>
                    <div class="pos-right">
                        <div class="pos-notional">$${parseFloat(p.notionalUsd).toFixed(2)}</div>
                        <div class="pos-carry">Фандинг: +${parseFloat(p.accruedCarryBps || 0).toFixed(1)} bps</div>
                    </div>
                `;
                posList.appendChild(card);
            });
        }

        // 4. System Action Footer
        const modeBadge = document.getElementById('mode-badge');
        const isArmed = sys.mainnetState === 'ARMED' || sys.lawfulState === 'MAINNET_BURN_IN_REAL_MONEY';
        modeBadge.textContent = isArmed ? 'MAINNET REAL MONEY' : 'TESTNET MAKER-ONLY';

        const systemModeEl = document.getElementById('system-mode');
        if (systemModeEl) systemModeEl.textContent = (currentData.mode || 'UNKNOWN').toUpperCase();

        const nextAction = document.getElementById('next-action');
        nextAction.textContent = sys.blocker ? ('Current Blocker: ' + sys.blocker) : 'MONITOR_MANAGED_ORDERS (70% Gross Exposure Limit)';

        // 5. Cash-and-Carry Satellite -- latest raw quarterly-futures basis signal, passed through
        // as-is by EdgeLibraryTelegramSnapshotBuilder.BuildCashAndCarry (calendar-based edge, kept
        // as its own section since it is structurally different from the interval-based edges above).
        const satelliteList = document.getElementById('satellite-list');
        if (satelliteList) {
            const cc = currentData.cashAndCarry;
            const contracts = (cc && cc.contracts) || [];
            if (contracts.length === 0) {
                satelliteList.innerHTML = '<div class="empty-note">Нет данных сигнала...</div>';
            } else {
                satelliteList.innerHTML = '';
                contracts.forEach(c => {
                    const row = document.createElement('div');
                    row.className = 'satellite-row';
                    const premium = parseFloat(c.premiumBps || 0).toFixed(1);
                    const days = parseFloat(c.daysToExpiry || 0).toFixed(0);
                    row.innerHTML = `
                        <span class="satellite-symbol">${c.quarterlySymbol || c.symbol || '-'}</span>
                        <span class="satellite-premium">${premium} bps (${days}d)</span>
                    `;
                    satelliteList.appendChild(row);
                });
            }
        }

        // 6. Backtest Reference -- historical aggregate stats, explicitly labeled backtest, never
        // conflated with the live paper track above.
        const backtestStats = document.getElementById('backtest-stats');
        const backtestDisclaimer = document.getElementById('backtest-disclaimer');
        const bt = currentData.backtestReference;
        if (backtestStats) {
            if (!bt || !bt.overall || !bt.overall.trades) {
                backtestStats.innerHTML = '<div class="empty-note">Нет данных бэктеста...</div>';
            } else {
                backtestStats.innerHTML = `
                    <div class="risk-item">
                        <span class="risk-label">Сделок</span>
                        <span class="risk-val">${bt.overall.trades}</span>
                    </div>
                    <div class="risk-item">
                        <span class="risk-label">Ср. net bps</span>
                        <span class="risk-val">${parseFloat(bt.overall.meanNetBps || 0).toFixed(1)}</span>
                    </div>
                    <div class="risk-item">
                        <span class="risk-label">Win rate</span>
                        <span class="risk-val">${parseFloat(bt.overall.winRatePct || 0).toFixed(1)}%</span>
                    </div>
                    <div class="risk-item">
                        <span class="risk-label">Источник</span>
                        <span class="risk-val">${bt.sourceFile || '-'}</span>
                    </div>
                `;
            }
        }
        if (backtestDisclaimer) {
            backtestDisclaimer.textContent = (bt && bt.disclaimer) || '';
        }
    }

    fetchSnapshot();
    setInterval(fetchSnapshot, 3000);
});
