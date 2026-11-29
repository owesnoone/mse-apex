"use strict";

const $ = id => document.getElementById(id);
const show = (id, value) => { $(id).textContent = value; };
const absent = "—";
const money = new Intl.NumberFormat("ru-RU", { style: "currency", currency: "USD", maximumFractionDigits: 2 });
const preciseMoney = new Intl.NumberFormat("ru-RU", { style: "currency", currency: "USD", minimumFractionDigits: 2, maximumFractionDigits: 6 });
const percent = new Intl.NumberFormat("ru-RU", { style: "percent", maximumFractionDigits: 1 });
const count = new Intl.NumberFormat("ru-RU");
const price = new Intl.NumberFormat("ru-RU", { maximumFractionDigits: 8 });
const day = new Intl.DateTimeFormat("ru-RU", { timeZone: "UTC", dateStyle: "medium" });
const timestamp = new Intl.DateTimeFormat("ru-RU", { timeZone: "UTC", dateStyle: "short", timeStyle: "short" });
const graphDay = new Intl.DateTimeFormat("ru-RU", { timeZone: "UTC", day: "numeric", month: "short" });
const cash = number => Number.isFinite(number) ? money.format(number) : absent;
const preciseCash = number => Number.isFinite(number) ? preciseMoney.format(number) : absent;
const decimal = number => Number.isFinite(number) ? price.format(number) : absent;
const dateTime = number => Number.isFinite(number) ? timestamp.format(number) : absent;
const sign = number => number > 0 ? "positive" : number < 0 ? "negative" : "dim";
const reasons = {
  "hold-expiry": "Срок удержания",
  "stop": "Стоп",
  "trailing-mfe": "Трейлинг-выход",
  "phantom-position-evicted-reconciled": "Расхождение сверено",
  "phantom-position-evicted": "Позиция не найдена",
  "degenerate-notional-evicted": "Нулевой номинал",
};
const reason = key => reasons[key] || key || "Причина не записана";

function element(tag, content, classes = "") {
  const item = document.createElement(tag);
  item.textContent = content;
  if (classes) item.className = classes;
  return item;
}

function definition(parent, label, value, classes = "") {
  const row = document.createElement("div");
  row.append(element("dt", label), element("dd", value, classes));
  parent.append(row);
}

let data;
try {
  data = JSON.parse($("apex-data").textContent);
  if (!Array.isArray(data.trades) || !data.trades.length) throw new Error("No trades");
} catch {
  show("dataset-label", "Требуется готовый отчёт");
  show("archive-range", "Соберите HTML через инструмент экспорта Trade Review.");
  for (const control of document.querySelectorAll("button, input, select")) control.disabled = true;
}

if (data?.trades?.length) init(data);

function init(report) {
  const sorted = [...report.trades].sort((a, b) => a.exitMs - b.exitMs || a.id - b.id);
  const first = sorted[0].exitMs;
  const last = sorted.at(-1).exitMs;
  const fills = sorted.filter(trade => trade.ordinary);
  const demo = report.mode === "demo";
  const sum = (rows, field) => rows.reduce((total, trade) => total + trade[field], 0);
  show("dataset-label", demo ? "Синтетический пример" : "Импортированный журнал");
  show("archive-range", day.format(first) + " — " + day.format(last) + " · UTC");
  show("metric-count", count.format(sorted.length));
  show("metric-coverage", count.format(fills.length) + " закрытий · " + count.format(sorted.length - fills.length) + " сверок");
  show("metric-notional", cash(sum(sorted, "notional")));
  const total = sum(sorted, "net");
  show("metric-net", cash(total));
  $("metric-net").classList.add(sign(total));
  show("metric-win", fills.length ? percent.format(fills.filter(trade => trade.net > 0).length / fills.length) : absent);

  const integrity = report.integrity;
  if (integrity?.state === "verified") {
    show("integrity", "Цепочка SHA-256 проверена · " + count.format(integrity.checked) + " записей · оценка фандинга для " + count.format(sorted.filter(trade => trade.funding !== null).length));
  } else if (integrity?.state === "links") {
    show("integrity", "Связность цепочки проверена · совпали хеши " + integrity.checked + " из " + integrity.linked + " записей");
  } else if (integrity?.state === "broken") {
    show("integrity", "Целостность цепочки не подтверждена · " + integrity.checked + " проверенных записей");
  } else {
    show("integrity", demo ? "Синтетический журнал" : "Сведения о цепочке отсутствуют");
  }
  if (report.journalSha) {
    $("archive-hash").hidden = false;
    show("hash-value", report.journalSha);
  }
  renderExchange(report.income, demo);
  initChart(sorted, first, last);
  initTrades(sorted, demo);
}

function renderExchange(income, demo) {
  if (!income) {
    show("exchange-coverage", "Экспорт биржевой сверки отсутствует");
    return;
  }
  const coverage = Number.isInteger(income.symbols_ok) && Number.isInteger(income.symbols_in_journal)
    ? " · " + income.symbols_ok + " из " + income.symbols_in_journal + " инструментов" : "";
  const measured = new Date(income.generated_utc).valueOf();
  const dateLabel = Number.isFinite(measured) ? day.format(measured) : "Дата неизвестна";
  show("exchange-coverage", dateLabel + coverage);
  const rows = [
    ["PnL биржи", income.realized_pnl],
    ["Комиссии", income.commission],
    ["Фандинг", income.funding_fee],
    ["Прочие начисления", income.other],
    ["Итог биржи", income.exchange_net],
  ];
  for (const [label, value] of rows) definition($("exchange-metrics"), label, cash(value), sign(value));
  const assets = Object.entries(income.non_usdt_income || {});
  for (const [asset, value] of assets) {
    definition($("exchange-metrics"), "Начисления в " + asset, decimal(value) + " " + asset, sign(value));
  }
  const coverageNote = demo ? "Синтетическая сверка." :
    income.full_sweep && income.symbols_failed === 0 ? "Охват сохранённого экспорта." : "Частичная сверка по инструментам.";
  show("exchange-note", coverageNote + " Суммы относятся к дате отчёта. Экспорт не содержит комиссий по отдельным сделкам.");
  if (income.per_symbol?.length) {
    $("exchange-detail").hidden = false;
    for (const row of income.per_symbol) {
      const tr = document.createElement("tr");
      tr.append(element("td", row.symbol), ...[row.commission, row.funding, row.exchange_net]
        .map(value => element("td", preciseCash(value), "numeric " + sign(value))));
      $("exchange-symbols").append(tr);
    }
  }
}

function initChart(sorted, first, last) {
  const canvas = $("chart");
  const controls = [...document.querySelectorAll("[data-days]")];
  let days = 0;
  let cumulative = 0;
  const points = sorted.map(trade => [trade.exitMs, cumulative += trade.net]);
  function draw() {
    const start = days ? Math.max(first, last - days * 86400000) : first;
    const index = points.findIndex(([time]) => time >= start);
    const values = [[start, index > 0 ? points[index - 1][1] : 0], ...points.slice(index)];
    drawChart(canvas, values, start, last);
  }
  for (const button of controls) {
    button.addEventListener("click", () => {
      days = Number(button.dataset.days);
      for (const item of controls) item.setAttribute("aria-pressed", String(item === button));
      draw();
    });
  }
  new ResizeObserver(draw).observe(canvas);
  draw();
}

function drawChart(canvas, values, start, end) {
  const context = canvas.getContext("2d");
  const width = canvas.clientWidth;
  const height = canvas.clientHeight;
  if (!context || width < 80 || height < 70) return;
  const ratio = window.devicePixelRatio || 1;
  canvas.width = Math.round(width * ratio);
  canvas.height = Math.round(height * ratio);
  context.scale(ratio, ratio);
  const padded = values.map(point => point[1]);
  const min = Math.min(0, ...padded);
  const max = Math.max(0, ...padded);
  const padding = Math.max(0.01, (max - min) * 0.09);
  const low = min - padding;
  const high = max + padding;
  const left = width < 360 ? 55 : 64;
  const right = width - 12;
  const top = 12;
  const bottom = height - 27;
  const x = time => left + (time - start) / Math.max(1, end - start) * (right - left);
  const y = value => bottom - (value - low) / (high - low) * (bottom - top);
  context.font = '11px "Segoe UI", sans-serif';
  context.fillStyle = "#a0acbd";
  context.textAlign = "right";
  context.textBaseline = "middle";
  for (let i = 0; i < 5; i++) {
    const value = high - (high - low) * i / 4;
    const row = y(value);
    context.fillText(cash(value), left - 9, row, left - 12);
    context.strokeStyle = "#323c4c";
    context.beginPath();
    context.moveTo(left, row);
    context.lineTo(right, row);
    context.stroke();
  }
  context.textAlign = "left";
  context.fillText(graphDay.format(start), left, height - 9);
  if (end > start) {
    context.textAlign = "right";
    context.fillText(graphDay.format(end), right, height - 9);
  }
  const gradient = context.createLinearGradient(0, top, 0, bottom);
  gradient.addColorStop(0, "#91eac454");
  gradient.addColorStop(1, "#91eac403");
  context.beginPath();
  context.moveTo(x(values[0][0]), bottom);
  for (const [time, value] of values) context.lineTo(x(time), y(value));
  context.lineTo(x(end), bottom);
  context.closePath();
  context.fillStyle = gradient;
  context.fill();

  context.beginPath();
  context.moveTo(x(values[0][0]), y(values[0][1]));
  for (const [time, value] of values.slice(1)) context.lineTo(x(time), y(value));
  context.strokeStyle = "#9ce9c8";
  context.lineWidth = 2;
  context.lineJoin = "round";
  context.stroke();
  context.fillStyle = "#c2f8e3";
  context.beginPath();
  context.arc(x(end), y(values.at(-1)[1]), 3.5, 0, Math.PI * 2);
  context.fill();
  canvas.setAttribute("aria-label", "Накопленный PnL на конец периода: " + cash(values.at(-1)[1]));
}

function initTrades(trades, demo) {
  const pageSize = 15;
  let page = 0;
  let filtered = [];
  const options = Array.from(new Set(trades.map(trade => trade.reason)));
  for (const key of options.sort((a, b) => reason(a).localeCompare(reason(b), "ru"))) {
    const choice = element("option", reason(key));
    choice.value = key;
    $("reason").append(choice);
  }
  const fieldSort = {
    new: (a, b) => b.exitMs - a.exitMs || b.id - a.id,
    old: (a, b) => a.exitMs - b.exitMs || a.id - b.id,
    profit: (a, b) => b.net - a.net,
    loss: (a, b) => a.net - b.net,
    notional: (a, b) => b.notional - a.notional,
  };
  function renderPage() {
    const start = page * pageSize;
    const shown = filtered.slice(start, start + pageSize);
    $("trade-rows").replaceChildren();
    for (const trade of shown) {
      const tr = document.createElement("tr");
      const label = document.createElement("td");
      const name = element("button", trade.symbol, "trade-link");
      name.type = "button";
      name.setAttribute("aria-label", "Сделка " + trade.symbol + ", " + dateTime(trade.exitMs));
      name.addEventListener("click", () => openTrade(trade));
      label.append(name, element("span", trade.side, "side " + (trade.side === "LONG" ? "positive" : "negative")));
      tr.append(label, element("td", dateTime(trade.exitMs), "dim"),
        element("td", decimal(trade.entryPrice), "numeric"),
        element("td", decimal(trade.exitPrice), "numeric"),
        element("td", cash(trade.notional), "numeric"),
        element("td", cash(trade.net), "numeric " + sign(trade.net)),
        element("td", reason(trade.reason), trade.ordinary ? "dim" : ""));
      $("trade-rows").append(tr);
    }
    if (!shown.length) {
      const empty = element("td", "По заданным фильтрам сделок нет.", "empty");
      empty.colSpan = 7;
      const row = document.createElement("tr");
      row.append(empty);
      $("trade-rows").append(row);
    }
    show("result-count", count.format(filtered.length) + " из " + count.format(trades.length));
    show("page-range", shown.length ? (start + 1) + "–" + (start + shown.length) + " из " + filtered.length : "0 записей");
    $("previous").disabled = page === 0;
    $("next").disabled = start + pageSize >= filtered.length;
    $("export").disabled = !filtered.length;
  }
  function update() {
    const text = $("search").value.trim().toUpperCase();
    const side = $("side").value;
    const exitReason = $("reason").value;
    filtered = trades.filter(trade => trade.symbol.toUpperCase().includes(text)
      && (!side || trade.side === side)
      && (!exitReason || trade.reason === exitReason)).sort(fieldSort[$("sort").value]);
    page = 0;
    renderPage();
  }
  $("search").addEventListener("input", update);
  for (const id of ["side", "reason", "sort"]) $(id).addEventListener("change", update);
  $("previous").addEventListener("click", () => { page--; renderPage(); });
  $("next").addEventListener("click", () => { page++; renderPage(); });
  $("export").addEventListener("click", () => exportCsv(filtered, demo));
  update();
}

function openTrade(trade) {
  show("detail-caption", trade.side + " · " + reason(trade.reason));
  show("detail-title", trade.symbol);
  show("detail-net", cash(trade.net));
  $("detail-net").className = "detail-net " + sign(trade.net);
  const fields = $("detail-fields");
  fields.replaceChildren();
  for (const [label, value] of [
    ["Вход (UTC)", dateTime(trade.entryMs)],
    ["Выход (UTC)", dateTime(trade.exitMs)],
    ["Цена входа", decimal(trade.entryPrice)],
    ["Цена выхода", decimal(trade.exitPrice)],
    ["Номинал входа по журналу", preciseCash(trade.notional)],
    ["Номинал выхода (оценка)", preciseCash(trade.exitNotional)],
    ["Оборот входа и выхода (оценка)", trade.exitNotional === null ? absent : preciseCash(trade.notional + trade.exitNotional)],
    ["Количество (оценка)", decimal(trade.quantity)],
    ["PnL по движению цены (расчёт)", preciseCash(trade.gross)],
    ["Фандинг (оценка из журнала)", preciseCash(trade.funding)],
    ["Разница сверки (расчёт)", preciseCash(trade.residual)],
    ["Комиссия этой сделки", "Нет записи"],
    ["Стратегия", trade.edge || absent],
  ]) definition(fields, label, value);
  show("detail-note", trade.ordinary ?
    "Разница сверки равна PnL по движению цены плюс оценка фандинга минус PnL журнала. Она может включать комиссию и расхождения учёта." :
    "Эта запись отражает сверку позиции. Расчёт объёма выхода и результата по движению цены для неё пропущен.");
  $("detail").showModal();
}

function exportCsv(trades, demo) {
  const columns = [
    ["journalRecord", "id"], ["symbol", "symbol"], ["side", "side"], ["entryUtc", "entryMs"], ["exitUtc", "exitMs"],
    ["entryPrice", "entryPrice"], ["exitPrice", "exitPrice"], ["entryNotionalUsd", "notional"],
    ["estimatedExitNotionalUsd", "exitNotional"], ["estimatedQuantity", "quantity"],
    ["journalPnlUsd", "net"], ["computedGrossUsd", "gross"], ["estimatedFundingUsd", "funding"],
    ["reconciliationResidualUsd", "residual"], ["closeReason", "reason"], ["strategy", "edge"],
  ];
  function cell(value) {
    if (value == null) return "";
    if (typeof value === "number") return String(value);
    const escaped = (/^[\s]*[=+\-@\t\r]/.test(value) ? "'" : "") + value;
    return '"' + escaped.replaceAll('"', '""') + '"';
  }
  const lines = [columns.map(([title]) => title).join(",")];
  for (const trade of trades) {
    lines.push(columns.map(([title, key]) =>
      cell(title.endsWith("Utc") ? new Date(trade[key]).toISOString() : trade[key])).join(","));
  }
  const blob = new Blob(["\ufeff", lines.join("\r\n")], { type: "text/csv;charset=utf-8" });
  const url = URL.createObjectURL(blob);
  const link = document.createElement("a");
  link.href = url;
  link.download = demo ? "apex-trades-sample.csv" : "apex-trades.csv";
  document.body.append(link);
  link.click();
  link.remove();
  setTimeout(() => URL.revokeObjectURL(url), 1000);
  show("feedback", "Скачивание CSV · " + count.format(trades.length) + " записей");
}
