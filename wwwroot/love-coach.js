// 연애 코치 페이지: 링크 복사, 답변 기다리는 동안 버튼 잠금, 실패하면 쓴 내용 되살리기
(function () {
    var copy = document.querySelector("[data-copy-link]");
    if (copy) copy.addEventListener("click", function () {
        var url = location.origin + location.pathname;
        var done = function () { copy.textContent = "복사했어요"; };
        if (navigator.clipboard) navigator.clipboard.writeText(url).then(done, function () { prompt("링크를 복사해 주세요", url); });
        else prompt("링크를 복사해 주세요", url);
    });

    // 궁합 테스트에서 넘어왔으면 두 사람 정보를 채워요
    try {
        var match = JSON.parse(localStorage.getItem("sb-match") || "null");
        var fill = document.querySelector("[data-match-fill], [data-coach-form]");
        if (match && fill) Object.keys(match).forEach(function (n) {
            var el = fill.querySelector("[name=" + n + "]");
            if (el && (!el.value || n === "stage")) el.value = match[n];
        });
    } catch (e) { }

    var print = document.querySelector("[data-print]");
    if (print) print.addEventListener("click", function () { window.print(); });

    // 결제 시작: 서버에 주문을 만들고 토스 결제창을 열어요
    var pays = document.querySelectorAll("[data-pay]");
    if (pays.length) {
        var sdk = document.createElement("script");
        sdk.src = "https://js.tosspayments.com/v2/standard";
        document.head.appendChild(sdk);
    }
    pays.forEach(function (pay) { pay.addEventListener("submit", function (e) {
        e.preventDefault();
        var btn = pay.querySelector("button[type=submit]");
        var err = pay.querySelector("[data-pay-error]");
        var label = btn.textContent;
        var fail = function (msg) {
            err.textContent = msg; err.hidden = false;
            btn.disabled = false; btn.textContent = label;
        };
        if (typeof TossPayments !== "function") return fail("결제창을 불러오지 못했어요. 새로고침 후 다시 눌러 주세요.");
        btn.disabled = true; btn.textContent = "결제창 여는 중…"; err.hidden = true;
        fetch("/love/pay/order", { method: "POST", body: new FormData(pay), credentials: "same-origin" })
            .then(function (r) {
                return r.json().catch(function () { return {}; }).then(function (j) { return { ok: r.ok && j.orderId, j: j }; });
            })
            .then(function (res) {
                if (!res.ok) throw new Error(res.j.error || "주문을 만들지 못했어요. 잠시 뒤 다시 눌러 주세요.");
                var o = res.j;
                var picked = pay.querySelector("[name=payMethod]:checked");
                var easy = picked && picked.value !== "CARD" ? picked.value : null;
                return TossPayments(o.clientKey).payment({ customerKey: o.customerKey }).requestPayment({
                    method: "CARD",
                    amount: { currency: "KRW", value: o.amount },
                    orderId: o.orderId,
                    orderName: o.orderName,
                    successUrl: location.origin + "/love/pay/success",
                    failUrl: location.origin + "/love/pay/fail?product=" + encodeURIComponent(pay.elements.product.value),
                    // 간편결제를 고르면 그 회사 결제창을 바로 열어요
                    card: easy ? { flowMode: "DIRECT", easyPay: easy } : { flowMode: "DEFAULT" }
                });
            })
            .catch(function (ex) {
                if (ex && (ex.code === "USER_CANCEL" || ex.code === "PAY_PROCESS_CANCELED")) return fail("결제를 취소하셨어요.");
                fail((ex && ex.message) || "결제창을 열지 못했어요. 잠시 뒤 다시 눌러 주세요.");
            });
    }); });

    // 스마트스토어에서 산 리포트: 두 사람 이야기를 저장하고 만들기 화면으로
    var input = document.querySelector("[data-report-input]");
    if (input) input.addEventListener("submit", function (e) {
        e.preventDefault();
        var btn = input.querySelector("button[type=submit]");
        var err = input.querySelector("[data-input-error]");
        btn.disabled = true; err.hidden = true;
        fetch(input.getAttribute("data-report-input"), { method: "POST", body: new FormData(input), credentials: "same-origin" })
            .then(function (r) {
                return r.json().catch(function () { return {}; }).then(function (j) {
                    if (!r.ok || !j.ok) throw new Error(j.error || "저장하지 못했어요. 잠시 뒤 다시 눌러 주세요.");
                    location.reload();
                });
            })
            .catch(function (ex) { err.textContent = ex.message; err.hidden = false; btn.disabled = false; });
    });

    // 결제한 리포트 만들기: 다 되면 새로고침, 안 되면 무료로 다시
    var make = document.querySelector("[data-report-make]");
    if (make) {
        var status = make.querySelector("[data-report-status]");
        var retry = make.querySelector("[data-report-retry]");
        var waiting = status.textContent;
        var failed = function () {
            status.textContent = "지금 AI가 붐벼서 리포트를 만들지 못했어요. 결제는 그대로 남아 있으니 잠시 뒤 다시 눌러 주세요.";
            retry.hidden = false;
        };
        var run = function () {
            retry.hidden = true; status.textContent = waiting;
            fetch(make.getAttribute("data-report-make"), { method: "POST", credentials: "same-origin" })
                .then(function (r) { return r.json(); })
                .then(function (j) {
                    if (j.state === "done") location.replace(location.pathname);
                    else if (j.state === "working") setTimeout(run, 4000);
                    else failed();
                })
                .catch(failed);
        };
        retry.addEventListener("click", run);
        run();
    }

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
