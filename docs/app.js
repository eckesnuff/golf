// Golf by Vilford. Webben visar bara: allt räknas i backend.
"use strict";

// Lokalt (index.html öppnad som fil, eller från localhost) går anropen till backend på din dator.
const API = location.protocol === "file:" || ["localhost", "127.0.0.1"].includes(location.hostname)
    ? "http://localhost:5080"
    : "https://api.golf.vilford.com";

const state = {
    token: null,     // sessionen hos backend; finns bara i minnet
    view: null,      // senaste RoundsView från backend
    manual: [],      // tänkta rundor: { courseId, score }
    greeted: false,
    syncing: false,
};

const $ = (selector) => document.querySelector(selector);

// ---------- Anrop till backend ----------

class ApiError extends Error {
    constructor(message, status) { super(message); this.status = status; }
}

async function api(path, { method = "GET", body } = {}) {
    const headers = { Accept: "application/json" };
    if (body) headers["Content-Type"] = "application/json";
    if (state.token) headers.Authorization = `Bearer ${state.token}`;

    const response = await fetch(API + path, { method, headers, body: body && JSON.stringify(body) });
    const data = await response.json().catch(() => null);
    if (response.status === 401 && state.token) endSession();
    if (!response.ok) throw new ApiError(data?.message || "Något gick fel. Försök igen.", response.status);
    return data;
}

// ---------- Inloggning och rundor ----------

async function login(golfId, password) {
    notify("Loggar in…");
    const session = await api("/api/session", { method: "POST", body: { golfId, password } });
    state.token = session.token;
    // Knyter sidvisningar i Application Insights till samma spelare som händelserna från backend.
    window.appInsights?.setAuthenticatedUserContext?.(session.golfId, undefined, true);
    state.greeted = false;
    document.body.classList.add("has-session");
    hidePanels();

    // Det som redan är sparat visas direkt; nya rundor hämtas sedan i bakgrunden.
    showRounds(await api("/api/rounds"));
    if (session.needsSync || !state.view.rounds.length) sync();
    else notify(`Inloggad. Rundorna hämtades ${formatSynced(state.view.lastSynced)}.`, "info", 2500);
}

async function sync() {
    if (state.syncing || !state.token) return;
    state.syncing = true;
    $("#syncBtn").disabled = true;
    notify("Hämtar nya rundor från Min Golf…");
    try {
        const result = await api("/api/rounds/sync", { method: "POST" });
        showRounds(state.manual.length ? await preview() : result.rounds);
        const uncalculated = result.rounds.uncalculated
            ? ` ${result.rounds.uncalculated} rundor räknas inte till handicap.` : "";
        notify((result.newRounds === 0 ? "Inga nya rundor sedan sist."
            : result.newRounds === 1 ? "1 ny runda hämtad." : `${result.newRounds} nya rundor hämtade.`) + uncalculated,
            "info", 3000);
    } catch (e) {
        fail(e);
    } finally {
        state.syncing = false;
        $("#syncBtn").disabled = false;
    }
}

const preview = () => api("/api/rounds/preview", { method: "POST", body: { manual: state.manual } });

async function addManualRound(courseId, score) {
    state.manual.push({ courseId, score });
    showRounds(await preview(), { store: false });
    hidePanels();
}

function endSession() {
    state.token = null;
    document.body.classList.remove("has-session");
    closeChat();
    notify("Sessionen har gått ut. Logga in igen.", "error", 4000);
}

// ---------- Visning ----------

const fmt = (value) => (Math.round(value * 10) / 10).toFixed(1).replace("-", "+");
const escape = (text) => String(text ?? "").replace(/[&<>"']/g, (c) => `&#${c.charCodeAt(0)};`);
const formatSynced = (date) => date ? new Date(date).toLocaleDateString("sv-SE", { day: "numeric", month: "long" }) : "aldrig";

function showRounds(view, { store = true } = {}) {
    state.view = view;
    if (store) localStorage.setItem("golf.rounds", JSON.stringify(view));
    document.body.classList.toggle("loaded", view.rounds.length > 0);

    $(".hcp span").textContent = view.index == null ? "–" : fmt(view.index);
    $(".synced").textContent = `Rundorna hämtades från Min Golf ${formatSynced(view.lastSynced)}.`;
    $(".stats").innerHTML = view.years
        .map((y) => `<div>${y.year}: snitt ${fmt(y.average)}, median ${fmt(y.median)}</div>`).join("");

    $(".summary tbody").innerHTML = view.rounds.map((r, i) => {
        const css = [r.counts && "counts", !r.recent && "old", r.manual && "manual"].filter(Boolean).join(" ");
        const pcc = r.pcc ? ` <span class="pcc">(${r.pcc > 0 ? "+" + r.pcc : r.pcc})</span>` : "";
        return `<tr class="${css}"><td>${i + 1}</td><td class="opt">${escape(r.date)}</td>`
            + `<td class="opt">${escape(r.course)}</td><td class="opt">${r.holes}</td>`
            + `<td>${r.points ?? ""}</td><td title="${r.hcp}">${fmt(r.hcp)}${pcc}</td></tr>`;
    }).join("");

    $("#course").innerHTML = view.courses
        .map((c) => `<option value="${c.id}">${escape(c.name)} (${c.playingHcp})</option>`).join("");
}

let messageTimer;
function notify(text, kind = "info", closeAfterMs = 0) {
    const el = $("#message");
    el.textContent = text;
    el.className = kind;
    clearTimeout(messageTimer);
    if (closeAfterMs) messageTimer = setTimeout(() => el.removeAttribute("class"), closeAfterMs);
}

function fail(error) {
    console.error(error);
    notify(error instanceof ApiError ? error.message : "Kunde inte nå servern. Försök igen.", "error", 5000);
}

function hidePanels() {
    document.querySelectorAll(".toggle").forEach((panel) => panel.classList.add("hidden"));
    document.body.classList.remove("chat-open");
}

function showPanel(id) {
    const panel = document.getElementById(id);
    document.querySelectorAll(".toggle").forEach((p) => p.classList.toggle("hidden", p !== panel));
    document.body.classList.toggle("chat-open", id === "chat");
    if (id === "chat") fitChatToScreen();
    // På mobilen fälls tangentbordet inte upp av sig självt: det skulle dölja Hasses hälsning.
    if (id !== "chat" || !matchMedia("(pointer: coarse)").matches) panel.querySelector("select, input")?.focus();
}

function closeChat() {
    $("#chat").classList.add("hidden");
    document.body.classList.remove("chat-open");
}

// iOS krymper inte sidan när tangentbordet öppnas. Chatten följer därför den yta som faktiskt syns.
function fitChatToScreen(event) {
    const viewport = window.visualViewport;
    if (!viewport) return;
    const chat = $("#chat");
    chat.style.setProperty("--vv-top", `${viewport.offsetTop}px`);
    chat.style.setProperty("--vv-height", `${viewport.height}px`);
    // När tangentbordet öppnas eller stängs: håll den senaste repliken synlig.
    if (event?.type === "resize") $("#chatMessages").scrollTop = $("#chatMessages").scrollHeight;
}

// ---------- Hasse ----------

function appendChat(role, content, { loading = false } = {}) {
    const messages = $("#chatMessages");
    const div = document.createElement("div");
    div.className = `chat-msg ${role}${loading ? " loading" : ""}`;
    if (loading) div.innerHTML = "<span>●</span><span>●</span><span>●</span>";
    // Svaren kan innehålla fritext från Min Golf (t.ex. markörnamn): rensa bort HTML och skript.
    else if (role === "assistant") div.innerHTML = DOMPurify.sanitize(marked.parse(content));
    else div.textContent = content;
    messages.appendChild(div);
    messages.scrollTop = messages.scrollHeight;
    return div;
}

async function openChat() {
    showPanel("chat");
    if (state.greeted) return;
    state.greeted = true;
    const loader = appendChat("assistant", "", { loading: true });
    try {
        appendChat("assistant", (await api("/api/hasse/greeting")).text);
    } catch (e) {
        state.greeted = false;
        console.error(e);
    } finally {
        loader.remove();
    }
}

async function ask(message) {
    appendChat("user", message);
    const button = $("#chatForm button");
    button.disabled = true;
    const loader = appendChat("assistant", "", { loading: true });
    try {
        const reply = await api("/api/hasse/messages", { method: "POST", body: { message } });
        appendChat("assistant", reply.text);
        if (reply.usage) console.log("usage", reply.usage);
    } catch (e) {
        appendChat("assistant", e instanceof ApiError ? e.message : "Något gick fel, försök igen.");
        console.error(e);
    } finally {
        loader.remove();
        button.disabled = false;
        $("#chatInput").focus();
    }
}

// ---------- Start ----------

function init() {
    localStorage.removeItem("player"); // gamla formatet
    const saved = localStorage.getItem("golf.rounds");
    if (saved) {
        try { showRounds(JSON.parse(saved), { store: false }); }
        catch { localStorage.removeItem("golf.rounds"); }
    }
    $("#golfId").value = localStorage.getItem("golfId") || "";

    document.querySelectorAll("[data-panel]").forEach((button) =>
        button.addEventListener("click", () => showPanel(button.dataset.panel)));
    $("#syncBtn").addEventListener("click", sync);
    $("#chatBtn").addEventListener("click", openChat);
    $("#chatClose").addEventListener("click", closeChat);
    window.visualViewport?.addEventListener("resize", fitChatToScreen);
    window.visualViewport?.addEventListener("scroll", fitChatToScreen);
    $(".hcp").addEventListener("click", () => $(".stats").classList.toggle("hidden"));

    $("#login").addEventListener("submit", async (e) => {
        e.preventDefault();
        const golfId = $("#golfId").value.trim();
        localStorage.setItem("golfId", golfId);
        const button = e.currentTarget.querySelector("button");
        button.disabled = true;
        try { await login(golfId, $("#password").value); }
        catch (error) { fail(error); }
        finally { button.disabled = false; }
    });

    $("#add").addEventListener("submit", async (e) => {
        e.preventDefault();
        const score = Number($("#score").value);
        if (!score) return;
        try { await addManualRound(Number($("#course").value), score); }
        catch (error) { fail(error); }
    });

    $("#chatForm").addEventListener("submit", (e) => {
        e.preventDefault();
        const message = $("#chatInput").value.trim();
        if (!message || !state.token) return;
        $("#chatInput").value = "";
        ask(message);
    });
}

document.addEventListener("DOMContentLoaded", init);
