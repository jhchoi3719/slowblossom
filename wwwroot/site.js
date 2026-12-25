(function () {
    function initSiteHeader() {
        var header = document.getElementById('site-header');
        var toggle = document.getElementById('site-nav-toggle');
        var nav = document.getElementById('site-nav');
        if (!header || !toggle || !nav) return;

        toggle.addEventListener('click', function () {
            var open = header.classList.toggle('site-header-open');
            toggle.setAttribute('aria-expanded', open ? 'true' : 'false');
            toggle.setAttribute('aria-label', open ? '메뉴 닫기' : '메뉴 열기');
        });

        nav.querySelectorAll('a').forEach(function (link) {
            link.addEventListener('click', function () {
                header.classList.remove('site-header-open');
                toggle.setAttribute('aria-expanded', 'false');
                toggle.setAttribute('aria-label', '메뉴 열기');
            });
        });

        window.addEventListener('scroll', function () {
            header.classList.toggle('site-header-scrolled', window.scrollY > 24);
        }, { passive: true });
    }

    function initGalleryTabs() {
        var tabsRoot = document.querySelector('[data-ssf-gallery-tabs]');
        var grid = document.querySelector('[data-ssf-gallery-grid]');
        if (!tabsRoot || !grid) return;

        var tabs = Array.prototype.slice.call(tabsRoot.querySelectorAll('[data-ssf-gallery-tab]'));
        var items = Array.prototype.slice.call(grid.querySelectorAll('[data-ssf-gallery-cat]'));

        function applyFilter(category) {
            tabs.forEach(function (tab) {
                tab.classList.toggle('is-active', tab.getAttribute('data-ssf-gallery-tab') === category);
            });
            items.forEach(function (item) {
                var cat = item.getAttribute('data-ssf-gallery-cat');
                var show = category === '전체' || cat === category;
                item.classList.toggle('is-hidden', !show);
            });
        }

        tabs.forEach(function (tab) {
            tab.addEventListener('click', function () {
                applyFilter(tab.getAttribute('data-ssf-gallery-tab') || '전체');
            });
        });

        applyFilter('전체');
    }

    function initGalleryViewer() {
        var triggers = Array.prototype.slice.call(document.querySelectorAll('[data-ssf-gallery-open]'));
        if (!triggers.length) return;

        var images = [];
        var index = 0;
        var lastTrigger = null;
        var viewer = buildViewer();

        function buildViewer() {
            var root = document.createElement('div');
            root.className = 'ssf-viewer';
            root.setAttribute('role', 'dialog');
            root.setAttribute('aria-modal', 'true');
            root.setAttribute('aria-label', '갤러리 사진 보기');
            root.hidden = true;
            root.innerHTML =
                '<div class="ssf-viewer-backdrop" data-ssf-viewer-close></div>' +
                '<div class="ssf-viewer-panel">' +
                '<button type="button" class="ssf-viewer-close" data-ssf-viewer-close aria-label="닫기"></button>' +
                '<button type="button" class="ssf-viewer-nav ssf-viewer-prev" data-ssf-viewer-prev aria-label="이전 사진"></button>' +
                '<div class="ssf-viewer-stage"><img class="ssf-viewer-image" alt="" /></div>' +
                '<button type="button" class="ssf-viewer-nav ssf-viewer-next" data-ssf-viewer-next aria-label="다음 사진"></button>' +
                '<div class="ssf-viewer-info">' +
                '<p class="ssf-viewer-caption"></p>' +
                '<p class="ssf-viewer-counter" aria-live="polite"></p>' +
                '<div class="ssf-viewer-dots" data-ssf-viewer-dots></div>' +
                '</div>' +
                '</div>';
            document.body.appendChild(root);
            return {
                root: root,
                image: root.querySelector('.ssf-viewer-image'),
                caption: root.querySelector('.ssf-viewer-caption'),
                counter: root.querySelector('.ssf-viewer-counter'),
                dots: root.querySelector('[data-ssf-viewer-dots]'),
                prev: root.querySelector('[data-ssf-viewer-prev]'),
                next: root.querySelector('[data-ssf-viewer-next]')
            };
        }

        function parseImages(trigger) {
            try {
                var parsed = JSON.parse(trigger.getAttribute('data-ssf-gallery-images') || '[]');
                return Array.isArray(parsed) ? parsed.filter(function (url) { return !!url; }) : [];
            } catch (err) {
                return [];
            }
        }

        function preload(url) {
            if (!url) return;
            var img = new Image();
            img.src = url;
        }

        // 마지막 장 다음은 첫 장으로, 첫 장 이전은 마지막 장으로 돌아옵니다.
        function show(next) {
            if (!images.length) return;
            var count = images.length;
            index = ((next % count) + count) % count;
            viewer.image.src = images[index];
            viewer.counter.textContent = count > 1 ? (index + 1) + ' / ' + count : '';
            Array.prototype.forEach.call(viewer.dots.children, function (dot, i) {
                dot.classList.toggle('is-active', i === index);
            });
            preload(images[(index + 1) % count]);
            preload(images[(index - 1 + count) % count]);
        }

        function renderDots(count) {
            viewer.dots.innerHTML = '';
            if (count < 2) return;
            for (var i = 0; i < count; i++) {
                var dot = document.createElement('button');
                dot.type = 'button';
                dot.className = 'ssf-viewer-dot';
                dot.setAttribute('aria-label', (i + 1) + '번째 사진');
                dot.addEventListener('click', (function (target) {
                    return function () { show(target); };
                })(i));
                viewer.dots.appendChild(dot);
            }
        }

        function open(trigger) {
            var list = parseImages(trigger);
            if (!list.length) return;

            images = list;
            lastTrigger = trigger;
            viewer.caption.textContent = trigger.getAttribute('data-ssf-gallery-caption') || '';
            viewer.root.classList.toggle('is-single', images.length < 2);
            renderDots(images.length);
            viewer.root.hidden = false;
            document.body.classList.add('ssf-viewer-open');
            show(0);
            viewer.next.focus();
        }

        function close() {
            viewer.root.hidden = true;
            viewer.image.removeAttribute('src');
            document.body.classList.remove('ssf-viewer-open');
            if (lastTrigger) lastTrigger.focus();
        }

        triggers.forEach(function (trigger) {
            trigger.addEventListener('click', function () { open(trigger); });
        });

        viewer.prev.addEventListener('click', function () { show(index - 1); });
        viewer.next.addEventListener('click', function () { show(index + 1); });
        viewer.root.querySelectorAll('[data-ssf-viewer-close]').forEach(function (el) {
            el.addEventListener('click', close);
        });

        document.addEventListener('keydown', function (event) {
            if (viewer.root.hidden) return;
            if (event.key === 'Escape') close();
            else if (event.key === 'ArrowRight') show(index + 1);
            else if (event.key === 'ArrowLeft') show(index - 1);
        });

        var touchStartX = null;
        viewer.root.addEventListener('touchstart', function (event) {
            touchStartX = event.touches.length === 1 ? event.touches[0].clientX : null;
        }, { passive: true });
        viewer.root.addEventListener('touchend', function (event) {
            if (touchStartX === null) return;
            var delta = event.changedTouches[0].clientX - touchStartX;
            touchStartX = null;
            if (Math.abs(delta) > 40) show(delta < 0 ? index + 1 : index - 1);
        });
    }

    function initMultiFilePickers() {
        if (document.documentElement.dataset.ssfMultiFileBound === '1') return;
        document.documentElement.dataset.ssfMultiFileBound = '1';
        document.addEventListener('change', function (event) {
            var input = event.target;
            if (!input || !input.matches || !input.matches('[data-ssf-multi-file]')) return;
            var label = input.closest('.site-admin-multi-image')
                && input.closest('.site-admin-multi-image').querySelector('[data-ssf-multi-file-label]');
            if (!label) return;
            var files = Array.prototype.slice.call(input.files || []);
            if (files.length === 0) {
                label.hidden = true;
                label.textContent = '';
                return;
            }
            var names = files.map(function (f) { return f.name; });
            label.hidden = false;
            label.textContent = files.length === 1
                ? '1장 선택: ' + names[0]
                : files.length + '장 선택: ' + names.join(', ');
        });
    }

    // 홈페이지 신청서: 사진 압축, 관심사 개수 제한, 기존 참가자 서류 생략
    var APPLY_MAX_SIDE = 1600;
    var APPLY_QUALITY = 0.82;
    var APPLY_MAX_BYTES = 10 * 1024 * 1024;

    function compressImage(file) {
        if (!window.createImageBitmap || !window.DataTransfer || !/^image\//.test(file.type))
            return Promise.resolve(file);
        return createImageBitmap(file).then(function (bitmap) {
            var scale = Math.min(1, APPLY_MAX_SIDE / Math.max(bitmap.width, bitmap.height));
            var canvas = document.createElement('canvas');
            canvas.width = Math.round(bitmap.width * scale);
            canvas.height = Math.round(bitmap.height * scale);
            var ctx = canvas.getContext('2d');
            ctx.fillStyle = '#ffffff';
            ctx.fillRect(0, 0, canvas.width, canvas.height);
            ctx.drawImage(bitmap, 0, 0, canvas.width, canvas.height);
            var accepted = /^image\/(jpeg|png)$/.test(file.type);
            return new Promise(function (resolve) {
                canvas.toBlob(function (blob) {
                    // jpg/png이면서 원본이 더 작을 때만 원본 유지. WebP·HEIC 등은 항상 jpg로 바꾼다.
                    if (!blob || (accepted && blob.size >= file.size)) { resolve(file); return; }
                    var name = file.name.replace(/\.[^.]+$/, '') + '.jpg';
                    resolve(new File([blob], name, { type: 'image/jpeg' }));
                }, 'image/jpeg', APPLY_QUALITY);
            });
        }).catch(function () { return file; });
    }

    function initApplyForm() {
        var form = document.getElementById('apply-form');
        if (!form) return;
        var pending = 0;
        var submit = document.getElementById('apply-submit');

        form.addEventListener('change', function (e) {
            var input = e.target;
            if (input && input.matches('input[type=file][data-compress]') && input.files && input.files[0]) {
                var original = input.files[0];
                pending++;
                if (submit) submit.disabled = true;
                compressImage(original).then(function (file) {
                    if (file !== original) {
                        var dt = new DataTransfer();
                        dt.items.add(file);
                        input.files = dt.files;
                    }
                }).finally(function () {
                    pending--;
                    if (submit && pending === 0) submit.disabled = false;
                });
            }
        });

        var interests = form.querySelector('.apply-interests');
        if (interests) {
            var max = parseInt(interests.getAttribute('data-max'), 10) || 3;
            var boxes = interests.querySelectorAll('input[type=checkbox]');
            var sync = function () {
                var count = Array.prototype.filter.call(boxes, function (b) { return b.checked; }).length;
                Array.prototype.forEach.call(boxes, function (b) { b.disabled = !b.checked && count >= max; });
            };
            interests.addEventListener('change', sync);
            sync();
        }

        var returning = document.getElementById('apply-returning');
        // 기존 참가자: 이름·연락처(·날짜·개인정보 동의)만 남기고 나머지 질문은 숨기고 필수 해제
        // 숨긴 칸은 꺼 둔다(disabled): 필수 검사에서도 빠지고, 고른 사진도 전송되지 않는다.
        var newOnlyFields = form.querySelectorAll('.apply-new-only input, .apply-new-only textarea, input.apply-new-only');
        var syncReturning = function () {
            var skip = !!(returning && returning.checked);
            Array.prototype.forEach.call(newOnlyFields, function (f) { f.disabled = skip; });
            form.classList.toggle('is-returning', skip);
            if (interests && !skip) interests.dispatchEvent(new Event('change'));
        };
        if (returning) returning.addEventListener('change', syncReturning);
        syncReturning();

        var dates = document.getElementById('apply-dates');
        form.addEventListener('submit', function (e) {
            if (dates && !dates.querySelector('input:checked')) {
                e.preventDefault();
                alert('참여 가능한 날짜를 1개 이상 선택해 주세요.');
                dates.scrollIntoView({ behavior: 'smooth', block: 'center' });
                return;
            }
            if (interests && !form.classList.contains('is-returning') && !interests.querySelector('input:checked')) {
                e.preventDefault();
                alert('관심사를 1개 이상 선택해 주세요.');
                interests.scrollIntoView({ behavior: 'smooth', block: 'center' });
                return;
            }
            var tooBig = Array.prototype.filter.call(form.querySelectorAll('input[type=file]:not(:disabled)'), function (f) {
                return f.files && f.files[0] && f.files[0].size > APPLY_MAX_BYTES;
            });
            if (tooBig.length > 0) {
                e.preventDefault();
                alert('10MB가 넘는 사진이 있어요. 다른 사진을 골라 주세요.');
                tooBig[0].scrollIntoView({ behavior: 'smooth', block: 'center' });
                return;
            }
            if (submit) {
                submit.disabled = true;
                submit.textContent = '보내는 중...';
            }
        });

        // 뒤로 가기로 돌아왔을 때 '보내는 중...'에 멈춰 있지 않게 한다.
        window.addEventListener('pageshow', function () {
            if (submit && pending === 0) {
                submit.disabled = false;
                submit.textContent = '신청하기';
            }
        });
    }

    // /love 연애 설문: 상황에 맞는 예시 문구, 글자 수, 중복 제출 막기
    function initLoveSurvey() {
        document.querySelectorAll('[data-love-survey]').forEach(function (form) {
            var textarea = form.querySelector('textarea[name="concern"]');
            var count = form.querySelector('[data-love-count]');
            var submit = form.querySelector('button[type="submit"]');
            if (!textarea) return;

            // 궁합을 보고 왔으면 상황과 MBTI를 미리 골라 둔다
            try {
                var m = JSON.parse(localStorage.getItem('sb-match') || 'null');
                if (m && !form.querySelector('input[name="mbti"]:checked')) {
                    form.querySelector('[name="status"]').value = { before: '연애 전', some: '썸 타는 중' }[m.stage] || '연애 중';
                    [['mbti', m.myMbti], ['partnerMbti', m.partnerMbti]].forEach(function (x) {
                        var el = form.querySelector('input[name="' + x[0] + '"][value="' + x[1] + '"]');
                        if (el) el.checked = true;
                    });
                }
            } catch (e) { /* 저장이 막힌 브라우저면 직접 고른다 */ }

            // 한 번에 하나씩 묻는다. 자바스크립트가 안 되면 전부 펼쳐진 채로 쓴다
            var steps = Array.prototype.slice.call(form.querySelectorAll('[data-step]'));
            var bar = form.querySelector('[data-love-steps]');
            var back = form.querySelector('[data-love-back]');
            var next = form.querySelector('[data-love-next]');
            var at = 0;
            var valid = function (step) {
                if (step.contains(textarea)) {
                    var n = textarea.value.trim().length;
                    textarea.setCustomValidity(n > 0 && n < textarea.minLength ? textarea.minLength + '자 이상 적어 주세요. 한두 문장이면 충분해요.' : '');
                }
                return Array.prototype.every.call(step.querySelectorAll('input, textarea, select'), function (el) { return el.checkValidity() || (el.reportValidity(), false); });
            };
            var show = function (n, move) {
                at = n;
                steps.forEach(function (s, i) { s.hidden = i !== n; });
                bar.hidden = false;
                bar.querySelector('b').textContent = (n + 1) + ' / ' + steps.length + ' · ' + steps[n].dataset.step;
                bar.querySelector('span').style.width = (n + 1) * 100 / steps.length + '%';
                back.hidden = n === 0;
                next.hidden = n === steps.length - 1;
                submit.hidden = n !== steps.length - 1;
                if (move) bar.scrollIntoView({ behavior: 'smooth', block: 'center' });
            };
            next.addEventListener('click', function () { if (valid(steps[at])) show(at + 1, true); });
            back.addEventListener('click', function () { show(at - 1, true); });
            form.addEventListener('keydown', function (e) {
                if (e.key === 'Enter' && e.target.tagName === 'INPUT' && at < steps.length - 1) { e.preventDefault(); next.click(); }
            });
            // 서버가 돌려보낸 뒤에는 비어 있는 첫 칸부터
            var wrong = steps.findIndex(function (s) { return Array.prototype.some.call(s.querySelectorAll('input, textarea'), function (el) { return !el.checkValidity(); }); });
            show(form.querySelector('.love-error') ? (wrong < 0 ? steps.length - 2 : wrong) : 0);

            textarea.addEventListener('input', function () {
                textarea.setCustomValidity('');
                if (count) count.textContent = textarea.value.length;
            });

            form.addEventListener('submit', function () {
                if (submit) {
                    submit.disabled = true;
                    submit.textContent = '여는 중...';
                }
            });
        });

        window.addEventListener('pageshow', function () {
            document.querySelectorAll('[data-love-survey] button[type="submit"]').forEach(function (b) {
                b.disabled = false;
                b.textContent = '완료하고 맛보기 열기';
            });
        });
    }

    // 홈페이지 갤러리: 화면에 가까워진 사진만 불러온다
    function initLazyThumbs() {
        var items = document.querySelectorAll('[data-ssf-lazy-thumb]');
        if (!items.length) return;
        function load(el) {
            var url = el.getAttribute('data-ssf-lazy-thumb');
            if (url) el.style.setProperty('--thumb', "url('" + url + "')");
            el.removeAttribute('data-ssf-lazy-thumb');
        }
        if (!('IntersectionObserver' in window)) {
            items.forEach(load);
            return;
        }
        var observer = new IntersectionObserver(function (entries) {
            entries.forEach(function (entry) {
                if (!entry.isIntersecting) return;
                load(entry.target);
                observer.unobserve(entry.target);
            });
        }, { rootMargin: '800px 0px' });
        items.forEach(function (el) { observer.observe(el); });
    }

    function boot() {
        initLazyThumbs();
        initLoveSurvey();
        initSiteHeader();
        initGalleryTabs();
        initGalleryViewer();
        initMultiFilePickers();
        initApplyForm();
    }

    if (document.readyState === 'loading')
        document.addEventListener('DOMContentLoaded', boot);
    else
        boot();
})();
