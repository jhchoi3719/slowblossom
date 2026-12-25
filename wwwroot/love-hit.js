// 어디서 왔는지(utm_source)와 버튼 횟수만 세요. 이름이나 고민은 보내지 않아요
(function () {
    var source = "direct";
    try {
        var from = new URLSearchParams(location.search).get("utm_source");
        if (from) localStorage.setItem("sb-source", JSON.stringify({ s: from.slice(0, 20), t: Date.now() }));
        var kept = JSON.parse(localStorage.getItem("sb-source") || "null");
        if (kept && Date.now() - kept.t < 30 * 864e5) source = kept.s;
    } catch (e) { /* 저장이 막힌 브라우저 */ }
    window.sbHit = function (name) {
        var url = "/love/hit?e=" + encodeURIComponent(name) + "&s=" + encodeURIComponent(source);
        if (navigator.sendBeacon) navigator.sendBeacon(url); else fetch(url, { method: "POST", keepalive: true });
    };
    try {
        if (!sessionStorage.getItem("sb-visit")) { sessionStorage.setItem("sb-visit", "1"); window.sbHit("visit"); }
    } catch (e) { window.sbHit("visit"); }
    document.addEventListener("click", function (ev) {
        var a = ev.target.closest && ev.target.closest("[data-hit]");
        if (a) window.sbHit(a.dataset.hit);
    });
    document.querySelectorAll("[data-source]").forEach(function (i) { i.value = source; });
})();
