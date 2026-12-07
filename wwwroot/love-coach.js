// 연애 코치 페이지: 링크 복사, 답변 기다리는 동안 버튼 잠금, 실패하면 쓴 내용 되살리기
(function () {
    var copy = document.querySelector("[data-copy-link]");
    if (copy) copy.addEventListener("click", function () {
        var url = location.origin + location.pathname;
        var done = function () { copy.textContent = "복사했어요"; };
        if (navigator.clipboard) navigator.clipboard.writeText(url).then(done, function () { prompt("링크를 복사해 주세요", url); });
        else prompt("링크를 복사해 주세요", url);
    });

    var form = document.querySelector("[data-coach-form]");
    if (!form) return;
    var key = "coach-draft:" + location.pathname;
    var fields = ["myName", "myMbti", "partnerName", "partnerMbti", "stage", "question"];
    try {
        var saved = JSON.parse(sessionStorage.getItem(key) || "null");
        if (saved && /[?&]error=/.test(location.search))
            fields.forEach(function (n) { if (saved[n]) form.elements[n].value = saved[n]; });
        sessionStorage.removeItem(key);
    } catch (e) { }

    form.addEventListener("submit", function () {
        try {
            var draft = {};
            fields.forEach(function (n) { draft[n] = form.elements[n].value; });
            sessionStorage.setItem(key, JSON.stringify(draft));
        } catch (e) { }
        var btn = form.querySelector("button[type=submit]");
        btn.disabled = true;
        btn.textContent = "답변을 쓰는 중…";
        form.querySelector(".coach-wait").hidden = false;
    });
})();
