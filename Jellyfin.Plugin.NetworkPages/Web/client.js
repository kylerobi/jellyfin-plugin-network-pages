/*
 * Network Pages: a page for each TV network and streaming platform, one with all of them, and links in the left menu.
 *
 * The pages live at Jellyfin's own list address with a "network" added (#/list?studioId=...&network=netflix). Jellyfin opens
 * its list there, this script hides that and draws the page on top, so the back button and the header keep working, and
 * without this script the link still opens Jellyfin's plain list.
 *
 * Names and descriptions from outside only ever go in with textContent.
 */
(function () {
    'use strict';
    if (window.__networkPages) return;
    window.__networkPages = true;

    var me = document.currentScript || document.querySelector('script[data-network-pages]');
    var src = me && me.src ? me.src : '';
    var at = src.indexOf('/NetworkPages/Assets/');
    var base = at >= 0 ? src.substring(0, at) : '';
    var version = (src.split('?v=')[1] || '');

    var info = null;        // answer of NetworkPages/Networks
    var userId = '';        // whose answer that is
    var root = null;        // the page
    var shown = '';         // what the page shows now
    var dialog = null;

    var ICONS = {
        left: 'M15.4 7.4 14 6l-6 6 6 6 1.4-1.4L10.8 12z',
        right: 'M8.6 16.6 10 18l6-6-6-6-1.4 1.4 4.6 4.6z',
        check: 'M9 16.2 4.8 12l-1.4 1.4L9 19 21 7l-1.4-1.4z',
        plus: 'M19 13h-6v6h-2v-6H5v-2h6V5h2v6h6z',
        clock: 'M12 2a10 10 0 1 0 0 20 10 10 0 0 0 0-20zm0 18a8 8 0 1 1 0-16 8 8 0 0 1 0 16zm.5-13H11v6l5.2 3.2.8-1.3-4.5-2.7z',
        close: 'M19 6.4 17.6 5 12 10.6 6.4 5 5 6.4 10.6 12 5 17.6 6.4 19 12 13.4 17.6 19 19 17.6 13.4 12z',
        play: 'M8 5v14l11-7z',
        down: 'M7.4 8.6 12 13.2l4.6-4.6L18 10l-6 6-6-6z',
        nest: 'M20 8H4V6h16zm-2-6H6v2h12zm4 10v8a2 2 0 0 1-2 2H4a2 2 0 0 1-2-2v-8a2 2 0 0 1 2-2h16a2 2 0 0 1 2 2zm-6 4-6-3.3v6.5z',
        grid: 'M4 4h7v7H4zm9 0h7v7h-7zM4 13h7v7H4zm9 0h7v7h-7z'
    };
    var STATES = { pending: 'Waiting for approval', processing: 'Requested', partial: 'Partly available', available: 'Available', blocked: 'Can\'t be requested' };

    // ---- Small helpers ----

    function h(tag, props) {
        var e = document.createElement(tag);
        Object.keys(props || {}).forEach(function (k) {
            var v = props[k];
            if (v === null || v === undefined || v === false) return;
            if (k === 'text') e.textContent = v;
            else if (k === 'on') Object.keys(v).forEach(function (n) { e.addEventListener(n, v[n]); });
            else e.setAttribute(k, v === true ? '' : v);
        });
        for (var i = 2; i < arguments.length; i++) {
            [].concat(arguments[i]).forEach(function (c) { if (c) e.appendChild(typeof c === 'string' ? document.createTextNode(c) : c); });
        }
        return e;
    }

    function icon(name) {
        var ns = 'http://www.w3.org/2000/svg';
        var svg = document.createElementNS(ns, 'svg');
        svg.setAttribute('viewBox', '0 0 24 24');
        svg.setAttribute('class', 'np-icon');
        svg.setAttribute('aria-hidden', 'true');
        var path = document.createElementNS(ns, 'path');
        path.setAttribute('d', ICONS[name]);
        svg.appendChild(path);
        return svg;
    }

    function api() {
        var a = window.ApiClient;
        try { return a && a.accessToken() && a.getCurrentUserId() ? a : null; } catch (e) { return null; }
    }

    function call(path, body) {
        var a = api();
        if (!a) return Promise.reject(new Error('Not signed in.'));
        return fetch(base + '/' + path, {
            method: body ? 'POST' : 'GET',
            cache: 'no-store',
            headers: Object.assign({ Authorization: 'MediaBrowser Token="' + encodeURIComponent(a.accessToken()) + '"' }, body ? { 'Content-Type': 'application/json' } : {}),
            body: body ? JSON.stringify(body) : undefined
        }).then(function (r) {
            return r.text().then(function (text) {
                var data = null;
                try { data = text ? JSON.parse(text) : null; } catch (e) { /* not JSON */ }
                if (!r.ok) throw new Error(data && data.message || 'Something went wrong. Try again in a moment.');
                return data;
            });
        });
    }

    function items(query) {
        var a = api();
        if (!a) return Promise.resolve({ Items: [], TotalRecordCount: 0 });
        return a.getItems(a.getCurrentUserId(), Object.assign({ Recursive: true, EnableTotalRecordCount: true, EnableImageTypes: 'Primary,Backdrop' }, query));
    }

    // Text that can be read on a colour: black on light ones, white on dark ones.
    function textOn(colour) {
        var n = parseInt(colour.slice(1), 16);
        var part = [n >> 16, (n >> 8) & 255, n & 255].map(function (v) { v /= 255; return v <= 0.03928 ? v / 12.92 : Math.pow((v + 0.055) / 1.055, 2.4); });
        return 0.2126 * part[0] + 0.7152 * part[1] + 0.0722 * part[2] > 0.36 ? '#111' : '#fff';
    }

    function paint(e, colour) {
        e.style.setProperty('--np-c', colour);
        e.style.setProperty('--np-on', textOn(colour));
    }

    function logoUrl(address) {
        return /^(Items|NetworkPages)\//.test(address) ? base + '/' + address : address;
    }

    // A small picture for the menu and the switcher: the logo, or a tile with the network's first letters.
    function letters(network) {
        var words = network.name.replace(/[^\p{L}\p{N}+ ]/gu, '').trim().split(/\s+/);
        var short = network.name.length <= 4 ? network.name : words.length > 1 ? words[0][0] + words[1][0] : words[0].slice(0, 1);
        var svg = '<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 68 40"><rect width="68" height="40" fill="' + network.colour + '"/><text x="34" y="28" text-anchor="middle" font-family="sans-serif" font-weight="700" font-size="'
            + (short.length > 3 ? 20 : 23) + '" fill="' + textOn(network.colour) + '">' + short.toUpperCase().replace(/&/g, '&amp;').replace(/</g, '&lt;') + '</text></svg>';
        return 'data:image/svg+xml,' + encodeURIComponent(svg);
    }

    // The network's pictures, best first: the administrator's, the white logo from TMDB, the library's, the app's icon.
    function pictures(network) {
        return [network.logo && { src: logoUrl(network.logo), kind: 'np-own' }, network.art && { src: network.art, kind: 'np-art' }, network.thumb && { src: logoUrl(network.thumb), kind: 'np-fill' }, network.icon && { src: network.icon, kind: 'np-app' }].filter(Boolean);
    }

    // Shows the first picture that loads, and otherwise the name (or what "none" draws).
    function drawFace(face, network, none) {
        var list = pictures(network);
        paint(face, network.colour);
        face.style.color = textOn(network.colour);
        (function next() {
            var one = list.shift();
            if (!one) { face.replaceChildren(none ? none() : h('span', { text: network.name, 'aria-hidden': 'true' })); return; }
            var img = h('img', { alt: '', loading: 'lazy', 'class': one.kind + (one.kind === 'np-art' && textOn(network.colour) !== '#fff' ? ' np-dark' : ''), src: one.src });
            img.addEventListener('error', next);
            face.replaceChildren(img);
        })();
        return face;
    }

    // For the left menu, where a logo would be too small to read.
    function smallPicture(network, cls) {
        var own = network.logo ? logoUrl(network.logo) : letters(network);
        var img = h('img', { 'class': cls, alt: '', src: own });
        img.addEventListener('error', function () { if (img.src.indexOf('data:') !== 0) img.src = letters(network); });
        return img;
    }

    // ---- Addresses ----

    function server() { var a = api(); return a ? a.serverId() : ''; }

    // "choices" is a category, or the page of a section with what is chosen there: { section: 'new', type: 'tv' }.
    function networkHref(network, choices) {
        return '#/list?' + (network.studioIds.length ? 'studioId=' + network.studioIds[0] : 'type=nextup') + '&serverId=' + server() + '&network=' + encodeURIComponent(network.key) + (typeof choices === 'string' ? '&category=' + choices
            : choices ? Object.keys(choices).map(function (k) { return choices[k] ? '&np-' + k + '=' + encodeURIComponent(choices[k]) : ''; }).join('') : '');
    }

    function allHref() { return '#/list?type=nextup&serverId=' + server() + '&networks=all'; }

    function detailsHref(id) { return '#/details?id=' + id + '&serverId=' + server(); }

    // "" (not ours), "*" (all networks) or a network's short name.
    function wanted() {
        var hash = location.hash;
        var q = hash.indexOf('?');
        if (q < 0 || !/^#!?\/?list(\.html)?$/.test(hash.slice(0, q))) return '';
        var params = new URLSearchParams(hash.slice(q + 1));
        return params.get('networks') === 'all' ? '*' : params.get('network') || '';
    }

    function wantedCategory() { return (/[?&]category=([a-z-]+)/.exec(location.hash) || [])[1] || ''; }

    // The page of a section and what is chosen there, from the address, so that going back to it keeps the filters. Null when it's another page.
    function wantedSection() {
        var params = new URLSearchParams(location.hash.slice(location.hash.indexOf('?') + 1));
        if (!SECTIONS[params.get('np-section')]) return null;
        var found = {};
        ['section', 'by', 'type', 'category', 'days', 'have', 'sort'].forEach(function (k) { found[k] = params.get('np-' + k) || ''; });
        return found;
    }

    // ---- Cards ----

    function picture(sources, name) {
        var pic = h('span', { 'class': 'np-pic' });
        sources = sources.filter(Boolean);
        function none() { pic.insertBefore(h('span', { 'class': 'np-noart', text: name, 'aria-hidden': 'true' }), pic.firstChild); }
        if (!sources.length) { none(); return pic; }
        var i = 0;
        var img = h('img', { alt: '', loading: 'lazy', decoding: 'async', src: sources[0] });
        img.addEventListener('error', function () {
            if (++i < sources.length) img.src = sources[i];
            else { img.remove(); none(); }
        });
        pic.appendChild(img);
        return pic;
    }

    function localImage(id, kind, width) { return base + '/Items/' + id + '/Images/' + kind + '?maxWidth=' + width + '&quality=90'; }

    function kindName(type) { return type === 'tv' ? 'Show' : 'Movie'; }

    // How long ago the platform added it.
    function when(date) {
        if (!date) return '';
        var p = date.split('-').map(Number);
        var now = new Date();
        var days = Math.round((Date.UTC(now.getFullYear(), now.getMonth(), now.getDate()) - Date.UTC(p[0], p[1] - 1, p[2])) / 864e5);
        if (!(days >= 0)) return '';
        return days === 0 ? 'Today' : days === 1 ? 'Yesterday' : days < 14 ? days + ' days ago' : new Date(p[0], p[1] - 1, p[2]).toLocaleDateString(undefined, { day: 'numeric', month: 'short', year: p[0] === now.getFullYear() ? undefined : 'numeric' });
    }

    function markFor(title) {
        var name = title.itemId || title.state === 'available' ? 'check' : title.state ? 'clock' : 'plus';
        return h('span', { 'class': 'np-mark' + (title.itemId ? ' np-have' : ''), title: title.itemId ? 'In your library' : STATES[title.state] || 'Not in your library' }, icon(name));
    }

    function titleCard(title, page, showDate, poster) {
        var wide = info.cards === 'wide' && !poster;
        var pic = picture(wide
            ? [title.itemId && localImage(title.itemId, 'Backdrop', 640), title.backdrop, title.poster]
            : [title.itemId && localImage(title.itemId, 'Primary', 400), title.poster], title.name);
        if (title.note) pic.appendChild(h('span', { 'class': 'np-badge', text: title.note }));
        pic.appendChild(markFor(title));
        var words = [h('span', { 'class': 'np-name', text: title.name }), h('span', { 'class': 'np-sub', text: [kindName(title.type), showDate && when(title.date) || title.year].filter(Boolean).join(' · ') })];
        var label = title.name + ', ' + kindName(title.type).toLowerCase() + (title.year ? ', ' + title.year : '') + (title.itemId ? ', in your library' : ', ' + (STATES[title.state] || 'not in your library').toLowerCase());
        var card = title.itemId
            ? h('a', { 'class': 'np-card', href: detailsHref(title.itemId), 'aria-label': label }, pic, words)
            : h('button', { 'class': 'np-card', type: 'button', 'aria-label': label, 'data-np-title': title.type + ':' + title.id, on: { click: function () { openTitle(title, page, card); } } }, pic, words);
        return card;
    }

    function itemCard(item) {
        var pic = picture([item.ImageTags && item.ImageTags.Primary && localImage(item.Id, 'Primary', 400) + '&tag=' + item.ImageTags.Primary], item.Name);
        return h('a', { 'class': 'np-card', href: detailsHref(item.Id) }, pic,
            h('span', { 'class': 'np-name', text: item.Name }), h('span', { 'class': 'np-sub', text: [item.Type === 'Series' ? 'Show' : 'Movie', item.ProductionYear].filter(Boolean).join(' · ') }));
    }

    // A title from Jellyfin in the shape of the platform's lists.
    function fromItem(item) {
        return { type: item.Type === 'Series' ? 'tv' : 'movie', name: item.Name, year: item.ProductionYear, overview: item.Overview || '', rating: item.CommunityRating ? Math.round(item.CommunityRating * 10) / 10 : null, itemId: item.Id };
    }

    // Buttons that move a strip sideways, for people without a touch screen. Gone when everything fits.
    function arrows(strip, what) {
        function move(way) { strip.scrollBy({ left: way * strip.clientWidth * 0.85 * (getComputedStyle(strip).direction === 'rtl' ? -1 : 1), behavior: 'smooth' }); }
        var back = h('button', { 'class': 'np-arrow', type: 'button', 'aria-label': 'Earlier in ' + what, disabled: true, on: { click: function () { move(-1); } } }, icon('left'));
        var on = h('button', { 'class': 'np-arrow', type: 'button', 'aria-label': 'More in ' + what, on: { click: function () { move(1); } } }, icon('right'));
        function update() {
            var x = Math.abs(strip.scrollLeft);
            back.disabled = x < 4;
            on.disabled = x + strip.clientWidth > strip.scrollWidth - 4;
            back.style.display = on.style.display = back.disabled && on.disabled ? 'none' : '';
        }
        strip.addEventListener('scroll', update, { passive: true });
        if (window.ResizeObserver) new ResizeObserver(update).observe(strip);
        return [back, on];
    }

    function row(heading, cards, href) {
        if (!cards.length) return null;
        var strip = h('div', { 'class': 'np-strip' }, cards);
        return h('section', { 'class': 'np-row' }, h('div', { 'class': 'np-head' }, title(heading, href), arrows(strip, heading)), strip);
    }

    // A section's heading, which opens its own page.
    function title(heading, href) {
        return h('h2', {}, href ? h('a', { 'class': 'np-open-section', href: href }, heading, icon('right')) : heading);
    }

    // A line of links to choose from, scrolled to the chosen one once it is on the page.
    function bar(nav, what) {
        var buttons = arrows(nav, what);
        var box = h('div', { 'class': 'np-bar' }, nav, buttons);
        box.toChosen = function () {
            var current = nav.querySelector('[aria-current]');
            if (current) nav.scrollLeft += current.getBoundingClientRect().left - nav.getBoundingClientRect().left - (nav.clientWidth - current.offsetWidth) / 2;
        };
        return box;
    }

    // ---- Parts of a network's page ----

    function switcher(current) {
        var nav = h('nav', { 'class': 'np-switch', 'aria-label': 'Choose a network' },
            h('a', { 'class': 'np-pick np-all', href: allHref(), 'aria-current': current ? null : 'page' }, icon('grid'), 'All Networks'));
        info.networks.forEach(function (n) {
            nav.appendChild(h('a', { 'class': 'np-pick', href: networkHref(n), 'aria-current': current === n ? 'page' : null }, drawFace(h('span', { 'class': 'np-mini' }), n, function () { return smallPicture(n, ''); }), n.name));
        });
        return bar(nav, 'networks');
    }

    // "networks" goes with the titles when they come from more than one, and each slide then says which.
    function hero(titles, page, href, networks) {
        if (!titles.length) return null;
        var now = 0, timer = 0;
        var slides = titles.map(function (t, i) {
            var img = h('img', { alt: '', decoding: 'async' });
            var sources = [t.itemId && localImage(t.itemId, 'Backdrop', 1920), t.backdrop].filter(Boolean);
            var s = 0;
            img.addEventListener('error', function () { if (++s < sources.length) img.src = sources[s]; else img.remove(); });
            var text = t.itemId ? 'Open' : STATES[t.state] || (page.canRequest ? 'Request' : 'More about this');
            var glyph = icon(t.itemId ? 'play' : t.state ? 'clock' : 'plus');
            var button = t.itemId
                ? h('a', { 'class': 'np-main', href: detailsHref(t.itemId) }, glyph, text)
                : h('button', { 'class': 'np-main', type: 'button', 'data-np-hero': t.type + ':' + t.id, on: { click: function () { openTitle(t, page, button); } } }, glyph, h('span', { text: text }));
            var of = networks && networks[i];
            var slide = h('div', { 'class': 'np-slide' }, img, h('div', { 'class': 'np-words' },
                of && h('a', { 'class': 'np-from', href: networkHref(of), 'aria-label': 'More from ' + of.name }, drawFace(h('span', { 'class': 'np-mini' }), of, function () { return smallPicture(of, ''); }), of.name),
                h('h2', { text: t.name }),
                h('div', { 'class': 'np-meta', text: [kindName(t.type), t.year, t.rating ? '★ ' + t.rating : ''].filter(Boolean).join(' · ') }),
                h('p', { 'class': 'np-about', text: t.overview }), button));
            if (of && info.look === 'network') paint(slide, of.colour);
            // Only the picture that is needed next is loaded.
            slide.load = function () { if (!img.getAttribute('src') && sources.length) img.src = sources[0]; };
            return slide;
        });
        var dots = titles.length > 1 ? h('div', { 'class': 'np-dots' }, titles.map(function (t, i) {
            return h('button', { type: 'button', 'aria-label': 'Show ' + t.name, on: { click: function () { go(i); start(); } } });
        })) : null;
        var box = h('section', { 'class': 'np-hero', 'aria-label': 'Featured' }, slides, href && h('a', { 'class': 'np-more-featured', href: href }, 'Featured', icon('right')), dots);
        function go(i) {
            now = i;
            slides.forEach(function (s, n) { s.classList.toggle('np-on', n === i); });
            slides[i].load();
            slides[(i + 1) % slides.length].load();
            if (dots) Array.prototype.forEach.call(dots.children, function (d, n) { if (n === i) d.setAttribute('aria-current', 'true'); else d.removeAttribute('aria-current'); });
        }
        function start() {
            clearInterval(timer);
            if (slides.length < 2 || matchMedia('(prefers-reduced-motion: reduce)').matches) return;
            timer = setInterval(function () {
                if (!box.isConnected) { clearInterval(timer); return; }
                if (!document.hidden && box.offsetWidth && !dialog && !box.matches(':hover') && !box.contains(document.activeElement)) go((now + 1) % slides.length);
            }, 8000);
        }
        if (slides.length > 1) swipe(box, slides, function () { return now; }, go, function () { clearInterval(timer); }, start);
        go(0);
        start();
        return box;
    }

    // Swiping through the slides with a finger or a pen: the next one comes along with it. Scrolling up and down stays the browser's
    // (touch-action in client.css).
    function swipe(box, slides, now, go, stop, start) {
        var at = null, swiped = false, settling = null;
        function put(slide, x) { slide.style.transform = x === null ? '' : 'translateX(' + x + 'px)'; }
        function place(dx, width) {
            var side = dx < 0 ? 1 : -1;
            var rtl = getComputedStyle(box).direction === 'rtl';
            var to = (now() + (rtl ? -side : side) + slides.length) % slides.length;
            if (at.to !== to) {
                if (at.to !== undefined) { slides[at.to].classList.remove('np-next'); put(slides[at.to], null); }
                at.to = to;
                slides[to].classList.add('np-next');
                slides[to].load();
            }
            at.side = side;
            put(slides[now()], dx);
            put(slides[to], dx + side * width);
        }
        function end(e) {
            if (!at || e.pointerId !== at.id) return;
            if (!at.active) { at = null; return; }
            if (at.to === undefined) { at = null; box.classList.remove('np-drag'); start(); return; }
            var width = box.clientWidth, dx = at.dx, speed = at.speed;
            // Far enough, or a quick flick the same way.
            var on = e.type === 'pointerup' && (e.timeStamp - at.time < 80 && Math.abs(speed) > .3 ? speed * dx > 0 : Math.abs(dx) > width * .25);
            var from = now(), to = at.to, side = at.side;
            at = null;
            box.classList.add('np-settle');
            put(slides[from], on ? -side * width : 0);
            put(slides[to], on ? 0 : side * width);
            settling = function () {
                clearTimeout(wait);
                settling = null;
                box.classList.remove('np-settle');
                if (on) go(to);
                put(slides[from], null);
                put(slides[to], null);
                slides[to].classList.remove('np-next');
                void box.offsetWidth;
                // Only now, or the slides would fade as well.
                box.classList.remove('np-drag');
                start();
            };
            var wait = setTimeout(settling, 260);
        }
        box.addEventListener('pointerdown', function (e) {
            if (e.pointerType === 'mouse' || !e.isPrimary) return;
            swiped = false;
            if (settling) settling();
            at = { id: e.pointerId, x: e.clientX, y: e.clientY, last: e.clientX, time: e.timeStamp, speed: 0 };
        });
        box.addEventListener('pointermove', function (e) {
            if (!at || e.pointerId !== at.id) return;
            var dx = e.clientX - at.x;
            if (!at.active) {
                var dy = Math.abs(e.clientY - at.y);
                if (Math.abs(dx) < 8 && dy < 8) return;
                if (dy >= Math.abs(dx)) { at = null; return; }
                at.active = swiped = true;
                at.x = e.clientX;
                dx = 0;
                stop();
                box.classList.add('np-drag');
                try { box.setPointerCapture(e.pointerId); } catch (x) { /* already lifted */ }
            }
            if (e.timeStamp > at.time) at.speed = (e.clientX - at.last) / (e.timeStamp - at.time);
            at.last = e.clientX;
            at.time = e.timeStamp;
            at.dx = dx;
            if (dx || at.to !== undefined) place(dx, box.clientWidth);
        });
        box.addEventListener('pointerup', end);
        box.addEventListener('pointercancel', end);
        // A swipe that started on a button doesn't press it.
        box.addEventListener('click', function (e) { if (swiped && e.detail) { swiped = false; e.preventDefault(); e.stopPropagation(); } }, true);
        // In the header's tab, Jellyfin itself goes to the next tab on a swipe.
        ['touchstart', 'touchmove', 'touchend'].forEach(function (name) { box.addEventListener(name, function (e) { e.stopPropagation(); }, { passive: true }); });
    }

    function library(network, category, href) {
        if (!network.studioIds.length || (category && !category.have)) return null;
        var STEP = 48;
        var kind = 'Series,Movie', order = 'SortName', loaded = 0, turn = 0;
        var grid = h('div', { 'class': 'np-grid' });
        var more = h('button', { 'class': 'np-main', type: 'button', text: 'Show more', on: { click: load } });
        var foot = h('div', { 'class': 'np-more', hidden: true }, more);
        var ORDERS = [['SortName', 'Name'], ['DateCreated', 'Recently added'], ['PremiereDate', 'Newest'], ['CommunityRating', 'Rating']];
        var sort = h('select', { 'aria-label': 'Sort by', on: { change: function () { order = sort.value; restart(); } } }, ORDERS.map(function (o) { return h('option', { value: o[0], text: o[1] }); }));
        var tabs = network.shows && network.movies && !category ? [['Series,Movie', 'All'], ['Series', 'Shows'], ['Movie', 'Movies']].map(function (t) {
            var tab = h('button', { 'class': 'np-tab', type: 'button', 'aria-pressed': String(t[0] === kind), text: t[1], on: { click: function () {
                kind = t[0];
                tabs.forEach(function (o) { o.setAttribute('aria-pressed', String(o === tab)); });
                restart();
            } } });
            return tab;
        }) : [];
        function restart() { loaded = 0; load(); }
        function load() {
            var mine = ++turn;
            more.disabled = true;
            items({ StudioIds: network.studioIds.join('|'), Genres: category ? category.genres.join('|') : undefined, IncludeItemTypes: kind, SortBy: order === 'SortName' ? order : order + ',SortName', SortOrder: order === 'SortName' ? 'Ascending' : 'Descending', StartIndex: loaded, Limit: STEP }).then(function (r) {
                if (mine !== turn) return;
                if (!loaded) grid.replaceChildren();
                r.Items.forEach(function (i) { grid.appendChild(itemCard(i)); });
                loaded += r.Items.length;
                foot.hidden = !r.Items.length || loaded >= r.TotalRecordCount;
                foot.style.display = foot.hidden ? 'none' : '';
                more.disabled = false;
            }).catch(function () {
                if (mine !== turn) return;
                more.disabled = false;
                if (!loaded) grid.replaceChildren(h('div', { text: 'These titles couldn\'t be loaded. Try again in a moment.' }));
            });
        }
        load();
        return h('section', { 'class': 'np-row' }, h('div', { 'class': 'np-head' }, title((category ? category.name + ' from ' : '') + network.name + ' in your library', href), h('div', { 'class': 'np-tools' }, tabs, sort)), grid, foot);
    }

    // Without a source for the platform's own lists, the rows are filled from the library.
    function fillFromLibrary(network, page) {
        if (!network.studioIds.length || (page.new.length && page.popular.length && page.featured.length)) return Promise.resolve(page);
        function get(sort, extra) {
            return items(Object.assign({ StudioIds: network.studioIds.join('|'), IncludeItemTypes: 'Series,Movie', SortBy: sort, SortOrder: 'Descending', Limit: 24, Fields: 'Overview', EnableTotalRecordCount: false }, extra))
                .then(function (r) { return r.Items.map(fromItem); }, function () { return []; });
        }
        return Promise.all([
            page.new.length ? page.new : get('DateCreated'),
            page.popular.length ? page.popular : get('CommunityRating'),
            page.featured.length ? page.featured : get('Random', { ImageTypes: 'Backdrop', Limit: 6 })
        ]).then(function (all) {
            if (!page.new.length) page.newSource = 'library';
            if (!page.popular.length) page.popularSource = 'library';
            if (!page.featured.length) page.featuredSource = 'library';
            page.new = all[0]; page.popular = all[1]; page.featured = all[2];
            return page;
        });
    }

    function credit(page) {
        var used = [page.newSource, page.popularSource];
        var parts = [];
        if (used.indexOf('streaming') >= 0) parts.push(['Streaming data by ', h('a', { href: 'https://www.movieofthenight.com/about/api', target: '_blank', rel: 'noopener noreferrer', text: 'Streaming Availability API by Movie of the Night' }), '. ']);
        if (used.indexOf('tmdb') >= 0) parts.push(['Titles and popularity from ', h('a', { href: 'https://www.themoviedb.org', target: '_blank', rel: 'noopener noreferrer', text: 'TMDB' }), ', streaming services from ', h('a', { href: 'https://www.justwatch.com', target: '_blank', rel: 'noopener noreferrer', text: 'JustWatch' }), '.']);
        return parts.length ? h('footer', { 'class': 'np-source' }, [].concat.apply([], parts)) : null;
    }

    // The last network's lists, so that going through its categories doesn't fetch them again.
    var last = null;

    function pageOf(network) {
        if (last && last.key === network.key && last.user === userId && Date.now() - last.at < 3e5) return Promise.resolve(last.page);
        var user = userId;
        return call('NetworkPages/Networks/' + encodeURIComponent(network.key)).then(function (page) { return fillFromLibrary(network, page); }).then(function (page) {
            last = { key: network.key, user: user, at: Date.now(), page: page };
            return page;
        });
    }

    // The pages of the sections, in the order the administrator chose.
    var SECTIONS = { featured: 'Featured', 'new': 'New', popular: 'Popular', library: 'Library' };

    // Null when the section has nothing for a page of its own.
    function sectionHref(network, page, name) {
        var there = name === 'library' ? network.studioIds.length : name === 'featured' ? page.featured.length && page.featuredSource !== 'library' : page[name].length;
        return there && page.order.indexOf(name) >= 0 ? networkHref(network, { section: name }) : null;
    }

    function categories(network, page, current, section) {
        function link(name, href, on) { return h('a', { 'class': 'np-tab', href: href, 'aria-current': on ? 'page' : null, text: name }); }
        var sections = page.order.map(function (name) { var href = sectionHref(network, page, name); return href && link(SECTIONS[name], href, name === section); }).filter(Boolean);
        if (!page.categories.length && !sections.length) return null;
        var nav = h('nav', { 'class': 'np-switch np-cats', 'aria-label': 'Choose a section or category' }, link('Overview', networkHref(network), !current && !section), sections,
            page.categories.length ? h('span', { 'class': 'np-line', 'aria-hidden': 'true' }) : null,
            page.categories.map(function (c) { return link(c.name, networkHref(network, c.key), c === current); }));
        return bar(nav, 'sections and categories');
    }

    // Titles that come page by page. "ask" gets a page and answers with { titles, next }, "next" being the page after it, or null.
    function pager(page, ask, showDate, nothing) {
        var number = 1, turn = 0, seen = {}, fresh = true;
        var list = { featured: [], 'new': [], popular: [], canRequest: page.canRequest };
        var wait = h('div', { 'class': 'np-wait', role: 'status', 'aria-label': 'Loading' });
        var grid = h('div', { 'class': 'np-grid' });
        var note = h('p', { 'class': 'np-note', role: 'status' });
        var more = h('button', { 'class': 'np-main', type: 'button', text: 'Show more', on: { click: load } });
        var foot = h('div', { 'class': 'np-more' }, more);
        function show(e, yes) { e.style.display = yes ? '' : 'none'; }
        function load() {
            var mine = ++turn, first = fresh;
            more.disabled = true;
            show(note, false);
            if (first) { grid.replaceChildren(); show(foot, false); show(wait, true); }
            ask(number).then(function (r) {
                if (mine !== turn) return;
                var before = grid.childElementCount;
                r.titles.forEach(function (t) {
                    var id = t.itemId || t.type + ':' + t.id;
                    if (seen[id]) return;
                    seen[id] = true;
                    list.popular.push(t);
                    grid.appendChild(titleCard(t, list, showDate(), true));
                });
                fresh = false;
                if (r.next) number = r.next;
                show(wait, false);
                show(foot, !!r.next);
                more.disabled = false;
                more.textContent = 'Show more';
                // Someone who pressed the button with the keyboard goes on at the first new title.
                if (!first && grid.children[before] && document.activeElement === document.body) grid.children[before].focus();
                if (!grid.childElementCount) { note.textContent = r.next ? 'Nothing on this page. There may be more.' : nothing(); show(note, true); }
            }).catch(function (e) {
                if (mine !== turn) return;
                show(wait, false);
                more.disabled = false;
                more.textContent = first ? 'Try again' : 'Show more';
                show(foot, true);
                note.textContent = e.message || 'These titles couldn\'t be loaded. Try again in a moment.';
                show(note, true);
            });
        }
        return { parts: [wait, grid, note, foot], restart: function () { number = 1; seen = {}; fresh = true; list.popular = []; load(); } };
    }

    function choose(label, options, value, changed, key) {
        var select = h('select', { 'aria-label': label, 'data-np-for': key, on: { change: function () { changed(select.value); } } }, options.map(function (o) { return h('option', { value: o[0], text: o[1] }); }));
        select.value = value;
        // An address that was typed or is old: the usual choice.
        if (select.selectedIndex < 0) { select.selectedIndex = 0; changed(select.value, true); }
        return select;
    }

    function own(page, section) { return section === 'library' || page[section + 'Source'] === 'library'; }

    // The page of a section: all of it, with filters. Without a source for the platform's own lists it is the library's.
    function sectionPage(network, page, chosen) {
        var name = chosen.section, fromLibrary = own(page, name);
        var added = page.newSource === 'streaming';
        var heading = name === 'library' || (fromLibrary && name === 'popular') ? network.name + ' in your library' : fromLibrary ? 'New from ' + network.name + ' in your library' : SECTIONS[name] + ' on ' + network.name;
        var tools = h('div', { 'class': 'np-tools np-filters', role: 'group', 'aria-label': 'Filters' });
        var clear = h('button', { 'class': 'np-tab', type: 'button', text: 'Clear filters', on: { click: function () {
            Object.keys(chosen).forEach(function (k) { if (k !== 'section') chosen[k] = ''; });
            changed();
            var first = tools.querySelector('button, select');
            if (first) first.focus();
        } } });
        var titles = pager(page, fromLibrary ? askLibrary : askServer, function () { return name === 'new' && !fromLibrary && chosen.sort !== 'rated' && chosen.sort !== 'popular'; }, function () { return filtered() ? 'Nothing matches these filters.' : 'There\'s nothing here right now.'; });

        function filtered() { return Object.keys(chosen).some(function (k) { return k !== 'section' && chosen[k]; }); }
        function byRelease() { return name !== 'new' || !added || chosen.by === 'released'; }

        function askServer(number) {
            var query = 'page=' + number + (name === 'new' && byRelease() ? '&by=released' : '');
            ['type', 'category', 'days', 'have', 'sort'].forEach(function (k) { if (chosen[k]) query += '&' + k + '=' + encodeURIComponent(chosen[k]); });
            return call('NetworkPages/Networks/' + encodeURIComponent(network.key) + '/Sections/' + name + '?' + query);
        }

        function askLibrary(number) {
            var STEP = 48, category = page.categories.filter(function (c) { return c.key === chosen.category; })[0];
            var order = chosen.sort || (name === 'new' ? 'DateCreated' : name === 'popular' ? 'CommunityRating' : 'SortName');
            return items({ StudioIds: network.studioIds.join('|'), Genres: category ? category.genres.join('|') : undefined, IncludeItemTypes: chosen.type === 'tv' ? 'Series' : chosen.type === 'movie' ? 'Movie' : 'Series,Movie',
                SortBy: order === 'SortName' ? order : order + ',SortName', SortOrder: order === 'SortName' ? 'Ascending' : 'Descending', StartIndex: (number - 1) * STEP, Limit: STEP }).then(function (r) {
                return { titles: r.Items.map(fromItem), next: number * STEP < r.TotalRecordCount ? number + 1 : null };
            }, function () { throw new Error('These titles couldn\'t be loaded. Try again in a moment.'); });
        }

        function pick(key, label, options) { return choose(label, options, chosen[key], function (v, quiet) { chosen[key] = v; if (!quiet) changed(key); }, key); }

        function drawTools(focus) {
            var parts = [];
            if (chosen.type !== 'tv' && chosen.type !== 'movie') chosen.type = '';
            if (fromLibrary ? network.shows && network.movies : page.hasMovies) {
                parts = [['', 'All'], ['tv', 'Shows'], ['movie', 'Movies']].map(function (t) {
                    return h('button', { 'class': 'np-tab', type: 'button', 'data-np-type': t[0], 'aria-pressed': String(chosen.type === t[0]), text: t[1], on: { click: function () { chosen.type = t[0]; changed('type:' + t[0]); } } });
                });
            } else chosen.type = '';
            if (!fromLibrary && name === 'new' && added && page.canSearch) parts.push(pick('by', 'New by', [['', 'Added to ' + network.name], ['released', 'Release date']]));
            var cats = page.categories.filter(function (c) { return fromLibrary ? c.have : c.browse || added; });
            if (cats.length) parts.push(pick('category', 'Category', [['', 'All categories']].concat(cats.map(function (c) { return [c.key, c.name]; }))));
            if (fromLibrary) {
                var orders = [['SortName', 'Name'], ['DateCreated', 'Recently added'], ['PremiereDate', 'Newest'], ['CommunityRating', 'Best rated']];
                var usual = name === 'new' ? 1 : name === 'popular' ? 3 : 0;
                orders.unshift(['', orders.splice(usual, 1)[0][1]]);
                parts.push(pick('sort', 'Sort by', orders));
            } else {
                var release = byRelease();
                if (!release) parts.push(pick('days', 'Added', [['', 'Last month'], ['14', 'Last 2 weeks'], ['7', 'Last week']]));
                else if (page.canSearch) parts.push(pick('days', 'Released', [['', name === 'featured' ? 'Last 2 years' : 'Any time'], ['365', 'Last year'], ['90', 'Last 3 months'], ['30', 'Last month']]));
                if (page.showsMissing) parts.push(pick('have', 'In your library', [['', 'All titles'], ['yes', 'In your library'], ['no', 'Not in your library']]));
                parts.push(pick('sort', 'Sort by', name === 'new' ? [['', 'Newest'], ['rated', 'Best rated']].concat(release ? [['popular', 'Most popular']] : [])
                    : [['', 'Most popular'], ['rated', 'Best rated']].concat(page.canSearch ? [['new', 'Newest']] : [])));
            }
            if (filtered()) parts.push(clear);
            tools.replaceChildren.apply(tools, parts);
            // The choices are drawn again, so the one that was used gets the focus back.
            var again = focus && (tools.querySelector(focus.indexOf('type:') ? 'select[data-np-for="' + focus + '"]' : 'button[data-np-type="' + focus.slice(5) + '"]'));
            if (again) again.focus();
        }

        function changed(key) {
            // The periods and orders are others for another kind of new.
            if (key === 'by') chosen.days = chosen.sort = '';
            drawTools(key);
            shown = pageId(network.key, '', chosen);
            // The address keeps the choices, without a step back for each. Jellyfin isn't told, so it doesn't load anything.
            history.replaceState(history.state, '', networkHref(network, chosen));
            titles.restart();
        }

        drawTools();
        titles.restart();
        return h('section', { 'class': 'np-row' }, h('div', { 'class': 'np-head' }, h('h2', { text: heading })), tools, titles.parts);
    }

    // A category: the network's titles page by page, then the library's.
    function browse(network, page, category) {
        var sort = 'popular';
        var titles = pager(page, function (number) {
            return call('NetworkPages/Networks/' + encodeURIComponent(network.key) + '/Categories/' + category.key + '?page=' + number + '&sort=' + sort).then(function (r) { return { titles: r.titles, next: r.more ? number + 1 : null }; });
        }, function () { return sort === 'new'; }, function () { return 'There\'s nothing here right now.'; });
        var order = choose('Sort by', [['popular', 'Most popular'], ['new', 'Newest'], ['rated', 'Best rated']], sort, function (v) { sort = v; titles.restart(); });
        titles.restart();
        return h('section', { 'class': 'np-row' }, h('div', { 'class': 'np-head' }, h('h2', { text: category.name + ' on ' + network.name }), h('div', { 'class': 'np-tools' }, order)), titles.parts);
    }

    function drawNetwork(network, wantedCat, chosen) {
        var body = h('div', {}, h('div', { 'class': 'np-wait', role: 'status', 'aria-label': 'Loading' }));
        var nav = switcher(network);
        root.replaceChildren(nav, h('h1', { 'class': 'np-hidden', text: network.name }), body);
        nav.toChosen();
        var mine = shown;
        pageOf(network).then(function (page) {
            if (shown !== mine) return;
            var category = page.categories.filter(function (c) { return c.key === wantedCat; })[0];
            var section = chosen && (own(page, chosen.section) ? network.studioIds.length : true) ? chosen : null;
            var cats = categories(network, page, category, section && section.section);
            function to(name) { return sectionHref(network, page, name); }
            var parts = {
                featured: function () { return hero(page.featured, page, to('featured')); },
                'new': function () { return row(page.newSource === 'library' ? 'New in your library' : page.newSource === 'tmdb' ? 'New releases' : 'New on ' + network.name, page.new.map(function (t) { return titleCard(t, page, true); }), to('new')); },
                popular: function () { return row(page.popularSource === 'library' ? 'Top rated in your library' : 'Popular on ' + network.name, page.popular.map(function (t) { return titleCard(t, page); }), to('popular')); },
                library: function () { return library(network, null, to('library')); }
            };
            var drawn = section ? [sectionPage(network, page, section)] : category
                ? [category.browse && browse(network, page, category), library(network, category)].filter(Boolean)
                : page.order.map(function (name) { return parts[name] && parts[name](); }).filter(Boolean);
            if (!drawn.length) drawn = [h('p', { 'class': 'np-note', text: 'There\'s nothing to show from ' + network.name + ' yet.' })];
            body.replaceChildren.apply(body, [cats].concat(drawn, category && category.browse ? credit({ popularSource: 'tmdb' }) : section ? !own(page, section.section) && credit({ newSource: page.newSource, popularSource: page.canSearch ? 'tmdb' : page.popularSource }) : credit(page)).filter(Boolean));
            if (cats) cats.toChosen();
        }).catch(function (e) {
            if (shown !== mine) return;
            body.replaceChildren(h('p', { 'class': 'np-note', role: 'alert', text: e.message }));
            var ours = library(network);
            if (ours) body.appendChild(ours);
        });
    }

    // "place" is the page, or our tab on the home screen.
    function drawAll(place) {
        var tiles = info.networks.map(function (n) {
            var face = drawFace(h('span', { 'class': 'np-face' }), n);
            var count = [n.shows && n.shows + (n.shows === 1 ? ' show' : ' shows'), n.movies && n.movies + (n.movies === 1 ? ' movie' : ' movies')].filter(Boolean).join(', ');
            var tile = h('a', { 'class': 'np-tile', href: networkHref(n) }, face, h('span', { 'class': 'np-name', text: n.name }), h('span', { 'class': 'np-sub', text: count || 'Nothing in your library yet' }));
            tile.words = n.name.toLowerCase();
            return tile;
        });
        var none = h('p', { 'class': 'np-note', text: tiles.length ? 'No network has that name.' : 'No networks yet. They appear once your library has shows from them.' });
        none.style.display = tiles.length ? 'none' : '';
        var find = h('input', { 'class': 'np-find', type: 'search', placeholder: 'Find a network', 'aria-label': 'Find a network', on: { input: function () {
            var text = find.value.trim().toLowerCase(), left = 0;
            tiles.forEach(function (t) { var yes = t.words.indexOf(text) >= 0; t.style.display = yes ? '' : 'none'; if (yes) left++; });
            none.style.display = left ? 'none' : '';
        } } });
        var top = allFeatured(place);
        place.replaceChildren.apply(place, [top && top.box, h('div', { 'class': 'np-head' }, h('h1', { 'class': 'np-title', style: 'padding:0;flex:1 1 auto', text: info.menuTitle }), tiles.length > 8 ? find : null), h('div', { 'class': 'np-tiles' }, tiles), none, top && top.credit].filter(Boolean));
    }

    // Featured titles of all networks, at the top of their page. Kept when the networks below are drawn again, and for a while when
    // someone comes back. In the header's tab they are only fetched once someone opens it.
    function allFeatured(place) {
        if (!info.allFeatured || !info.networks.length) return null;
        var top = place.npTop;
        if (top && top.user === userId && Date.now() - top.at < 18e5) return top;
        top = place.npTop = { user: userId, at: Date.now(), box: h('div', { 'class': 'np-top-all' }, h('div', { 'class': 'np-hero np-empty', role: 'status', 'aria-label': 'Loading' })), credit: h('div', {}) };
        var tries = 0;
        function current() { return place.npTop === top && userId === top.user; }
        function ask() {
            call('NetworkPages/Featured').then(function (page) {
                if (!current()) return;
                if (page.more) top.at = Date.now() - 174e4;    // more networks by the time someone comes back
                // The first time, the server may still be getting the networks' titles.
                if (page.titles.length < 3 && page.more && tries++ < 3) { setTimeout(function () { if (current()) ask(); }, 3000); return; }
                return page.titles.length < 3 ? allFromLibrary(page) : page;
            }).then(function (page) {
                if (!page || !current()) return;
                var titles = [], networks = [];
                page.titles.forEach(function (t) {
                    var n = info.networks.filter(function (o) { return o.key === t.network; })[0];
                    if (n) { titles.push(t.title); networks.push(n); }
                });
                var box = hero(titles, { canRequest: page.canRequest, featured: titles, 'new': [], popular: [] }, null, networks);
                var from = credit(page);
                top.box.replaceChildren.apply(top.box, box ? [box] : []);
                top.credit.replaceChildren.apply(top.credit, box && from ? [from] : []);
            }).catch(function () {
                // The networks themselves are there. Tried again the next time the page is opened.
                if (current()) { top.box.replaceChildren(); top.at = 0; }
            });
        }
        if (place === root || !window.IntersectionObserver) ask();
        else {
            var seen = new IntersectionObserver(function (e) { if (e.some(function (x) { return x.isIntersecting; })) { seen.disconnect(); ask(); } });
            seen.observe(top.box);
        }
        return top;
    }

    // Without other sources, or for someone who only sees the library: filled up with some of its titles.
    function allFromLibrary(page) {
        var ids = {};
        info.networks.forEach(function (n) { n.studioIds.forEach(function (id) { if (Object.keys(ids).length < 60) ids[id] = n; }); });
        if (!Object.keys(ids).length) return Promise.resolve(page);
        return items({ StudioIds: Object.keys(ids).join('|'), IncludeItemTypes: 'Series,Movie', SortBy: 'Random', ImageTypes: 'Backdrop', Limit: 40, Fields: 'Overview,Studios', EnableTotalRecordCount: false }).then(function (r) {
            var used = {}, first = [], rest = [];
            r.Items.forEach(function (i) {
                var n = (i.Studios || []).map(function (s) { return ids[String(s.Id).replace(/-/g, '')]; }).filter(Boolean)[0];
                if (!n) return;
                (used[n.key] ? rest : first).push({ network: n.key, title: fromItem(i) });
                used[n.key] = true;
            });
            var there = page.titles.map(function (t) { return t.title.itemId; });
            page.titles = page.titles.concat(first.concat(rest).filter(function (t) { return there.indexOf(t.title.itemId) < 0; })).slice(0, 10);
            return page;
        });
    }

    // ---- A title that isn't in the library ----

    function setState(title, state, page) {
        var id = title.type + ':' + title.id;
        [page].concat(last ? last.page : []).forEach(function (p) { [p.featured, p.new, p.popular].forEach(function (list) { list.forEach(function (t) { if (t.type === title.type && t.id === title.id) t.state = state; }); }); });
        Array.prototype.forEach.call(document.querySelectorAll('[data-np-title="' + id + '"] .np-mark'), function (m) { m.replaceWith(markFor({ state: state })); });
        Array.prototype.forEach.call(document.querySelectorAll('[data-np-hero="' + id + '"]'), function (b) { b.replaceChildren(icon('clock'), h('span', { text: STATES[state] || 'Requested' })); });
    }

    function closeDialog() {
        if (!dialog) return;
        var d = dialog;
        dialog = null;
        document.removeEventListener('keydown', d.keys, true);
        d.remove();
        if (d.from && d.from.isConnected) d.from.focus();
    }

    function openTitle(title, page, from) {
        closeDialog();
        var says = h('p', { 'class': 'np-says', role: 'status' });
        var act = h('div', {});
        var about = h('p', { text: title.overview || 'There\'s no description for this title.' });
        var meta = h('div', { 'class': 'np-meta', text: [kindName(title.type), title.year, title.rating ? '★ ' + title.rating : ''].filter(Boolean).join(' · ') });
        var art = h('img', { alt: '', src: title.backdrop || title.poster });
        art.addEventListener('error', function () { art.remove(); });
        var close = h('button', { 'class': 'np-close', type: 'button', 'aria-label': 'Close', on: { click: closeDialog } }, icon('close'));
        var box = h('div', { 'class': 'np-box', role: 'dialog', 'aria-modal': 'true', 'aria-label': title.name }, close,
            h('div', { 'class': 'np-top' }, title.backdrop || title.poster ? art : null),
            h('div', { 'class': 'np-in' }, h('h2', { text: title.name }), meta, about, act, says));
        var d = dialog = h('div', { 'class': 'np-dialog', on: { mousedown: function (e) { if (e.target === d) closeDialog(); } } }, box);
        // In the colours of what was pressed.
        ['--np-c', '--np-on'].forEach(function (name) { d.style.setProperty(name, getComputedStyle(from).getPropertyValue(name)); });
        d.from = from;
        d.keys = function (e) {
            if (e.key === 'Escape') { e.preventDefault(); e.stopPropagation(); closeDialog(); return; }
            if (e.key !== 'Tab') return;
            var all = Array.prototype.filter.call(box.querySelectorAll('button,input,a[href]'), function (x) { return !x.disabled; });
            var first = all[0], last = all[all.length - 1];
            if (e.shiftKey && document.activeElement === first) { e.preventDefault(); last.focus(); }
            else if (!e.shiftKey && document.activeElement === last) { e.preventDefault(); first.focus(); }
            else if (!box.contains(document.activeElement)) { e.preventDefault(); first.focus(); }
        };
        document.addEventListener('keydown', d.keys, true);
        document.body.appendChild(d);
        close.focus();
        if (!page.canRequest) { act.appendChild(h('p', { 'class': 'np-meta', text: 'This isn\'t in your library.' })); return; }

        function say(text, bad) { says.textContent = text; says.classList.toggle('np-bad', !!bad); }
        act.appendChild(h('div', { 'class': 'np-wait', style: 'min-height:5rem', role: 'status', 'aria-label': 'Loading' }));
        call('NetworkPages/Titles/' + title.type + '/' + title.id).then(function (t) {
            if (dialog !== d) return;
            if (t.overview) about.textContent = t.overview;
            meta.textContent = [kindName(title.type), t.year || title.year, t.genres.slice(0, 3).join(', '), t.runtime && title.type === 'movie' ? t.runtime + ' min' : '', title.rating ? '★ ' + title.rating : ''].filter(Boolean).join(' · ');
            draw(t);
        }).catch(function (e) { if (dialog === d) { act.replaceChildren(); say(e.message, true); } });

        function draw(t) {
            act.replaceChildren();
            if (!t.canRequest) { say('You don\'t have a Seerr account yet, so you can\'t request titles. Ask your administrator to add you.'); return; }
            if (t.state === 'blocked') { say('This title can\'t be requested.'); return; }
            if (title.type === 'movie') {
                if (t.state) { say(t.state === 'available' ? 'This is already on the server. It may be in a library you can\'t open.' : STATES[t.state] + '.'); return; }
                act.appendChild(h('div', { 'class': 'np-foot' }, sender('Request this movie', function () { return []; })));
                return;
            }
            var open = t.seasons.filter(function (s) { return !s.state || s.state === 'partial'; });
            if (!t.seasons.length) { say('Seerr doesn\'t list any seasons for this show yet.'); return; }
            var boxes = [];
            var list = h('ul', { 'class': 'np-seasons' }, t.seasons.map(function (s) {
                var free = open.indexOf(s) >= 0;
                var tick = h('input', { type: 'checkbox', disabled: !free, on: { change: update } });
                tick.checked = !free;
                if (free) boxes.push({ tick: tick, n: s.number });
                return h('li', {}, h('label', { 'class': free ? '' : 'np-off' }, tick, h('span', { text: s.name }), h('small', { text: STATES[s.state] || [s.episodes + (s.episodes === 1 ? ' episode' : ' episodes'), s.year].filter(Boolean).join(' · ') })));
            }));
            act.appendChild(list);
            if (!open.length) { say('Every season is already requested or available.'); return; }
            // One season is the only choice there is. With more, people choose.
            if (boxes.length === 1) boxes[0].tick.checked = true;
            var send = sender('Request', function () { return boxes.filter(function (b) { return b.tick.checked; }).map(function (b) { return b.n; }); });
            var every = boxes.length > 1 ? h('label', { style: 'display:flex;gap:.5em;align-items:center;cursor:pointer' }, h('input', { type: 'checkbox', on: { change: function (e) { boxes.forEach(function (b) { b.tick.checked = e.target.checked; }); update(); } } }), 'All seasons') : null;
            act.appendChild(h('div', { 'class': 'np-foot' }, send, every));
            update();
            function update() {
                if (!send) return;
                var n = boxes.filter(function (b) { return b.tick.checked; }).length;
                send.disabled = !n;
                send.lastChild.textContent = n > 1 ? 'Request ' + n + ' seasons' : n === 1 ? 'Request 1 season' : 'Choose a season';
                if (every) every.firstChild.checked = n === boxes.length;
            }
        }

        function sender(label, seasons) {
            var button = h('button', { 'class': 'np-main', type: 'button', on: { click: function () {
                button.disabled = true;
                say('Sending your request…');
                call('NetworkPages/Requests', { type: title.type, id: title.id, seasons: seasons() }).then(function (r) {
                    setState(title, r.state, page);
                    if (dialog !== d) return;
                    act.replaceChildren();
                    say(r.state === 'pending' ? 'Requested. An administrator will look at it.' : 'Requested. It will show up in your library when it\'s ready.');
                    close.focus();
                }).catch(function (e) { button.disabled = false; if (dialog === d) say(e.message, true); });
            } } }, icon('plus'), h('span', { text: label }));
            return button;
        }
    }

    // ---- Opening and closing the page ----

    function pageId(want, category, section) {
        return want + (section ? '|' + JSON.stringify(section) : category ? '|' + category : '');
    }

    function route() {
        var want = wanted();
        var section = wantedSection();
        var category = section ? '' : wantedCategory();
        if (!want || !api()) { hide(); return; }
        if (!info) { refresh(); return; }
        if (!info.enabled) { hide(); return; }
        var network = want === '*' ? null : info.networks.filter(function (n) { return n.key === want; })[0];
        // A network that is gone or hidden: Jellyfin's own list stays, or all networks when there is none.
        if (want !== '*' && !network) {
            if (/[?&]studioId=/.test(location.hash)) { hide(); return; }
            want = '*';
        }
        var id = network ? pageId(want, category, section) : want;
        if (id === shown) return;
        closeDialog();
        shown = id;
        if (!root) {
            root = h('main', { id: 'np' });
            document.body.appendChild(root);
        }
        root.hidden = false;
        root.classList.toggle('np-wide', info.cards === 'wide');
        root.classList.toggle('np-tinted', info.look === 'network' && !!network);
        if (network && info.look === 'network') paint(root, network.colour);
        else { root.style.removeProperty('--np-c'); root.style.removeProperty('--np-on'); }
        var header = document.querySelector('.skinHeader');
        var bar = document.querySelector('.MuiAppBar-root');
        var height = Math.max(header ? header.offsetHeight : 0, bar ? bar.offsetHeight : 0);
        root.style.setProperty('--np-top', (height || 64) + 8 + 'px');
        document.documentElement.classList.add('np-open');
        if (network) drawNetwork(network, category, section); else drawAll(root);
        window.scrollTo(0, 0);
    }

    function hide() {
        if (!shown) return;
        shown = '';
        closeDialog();
        document.documentElement.classList.remove('np-open');
        if (root) { root.hidden = true; root.replaceChildren(); }
    }

    // ---- Left menu ----

    var SECTION = 'data-np-menu';

    function menuEntries() {
        if (!info || !info.enabled || !info.showInMenu || !info.networks.length) return [];
        return [{ name: 'All Networks', href: allHref(), picture: null }].concat(info.networks.slice(0, info.menuCount).map(function (n) { return { name: n.name, href: networkHref(n), picture: function () { return smallPicture(n, 'np-mi'); } }; }));
    }

    // The item that the networks are nested under. It opens and closes them, and the browser remembers which.
    // Closed until someone opens it.
    var FOLD = 'np.menu.folded', opened = false;

    function isFolded() {
        try { return localStorage.getItem(FOLD) !== '0'; } catch (e) { return !opened; }
    }

    function nest(menu, head) {
        function draw() {
            menu.classList.toggle('np-folded', isFolded());
            head.setAttribute('aria-expanded', String(!isFolded()));
        }
        function toggle(e) {
            // Jellyfin's phone menu closes on any click it hears of.
            e.preventDefault();
            e.stopPropagation();
            opened = isFolded();
            try { localStorage.setItem(FOLD, opened ? '0' : '1'); } catch (x) { /* only until the page is loaded again */ }
            draw();
        }
        menu.classList.add('np-nest');
        head.classList.add('np-nest-head');
        // For Tabs and Menus: this isn't an entry of its own.
        head.setAttribute('data-menu-heading', '');
        head.setAttribute('role', 'button');
        head.setAttribute('tabindex', '0');
        var arrow = icon('down');
        arrow.setAttribute('class', 'np-arrow');
        head.appendChild(arrow);
        head.addEventListener('click', toggle);
        head.addEventListener('keydown', function (e) { if (e.key === 'Enter' || e.key === ' ') toggle(e); });
        draw();
    }

    function mark(a) {
        // The section keeps this name, so Tabs and Menus knows it again when the heading changes.
        a.setAttribute('data-menu-section', 'Networks');
        a.setAttribute('data-menu-title', info.menuTitle);
        // Where Tabs and Menus puts the section until someone moves it.
        a.setAttribute('data-menu-inside', 'Libraries');
        if (!info.menuNested) return;
        a.setAttribute('data-menu-nested', info.menuTitle);
        a.setAttribute('data-menu-icon', 'subscriptions');
        a.setAttribute('data-menu-folded', '');
    }

    // Jellyfin's newer layout, and KefinTweaks' menu, which copies it: an entry is made from one that is already there.
    function addToList(box, list) {
        var template = Array.prototype.filter.call(list.querySelectorAll(':scope > li'), function (li) { return li.querySelector('a') && !li.querySelector('h6'); }).pop();
        var entries = menuEntries();
        if (!template || !entries.length) return;
        var ul = list.cloneNode(false);
        ul.removeAttribute('aria-labelledby');
        ul.removeAttribute('id');
        ul.setAttribute(SECTION, '');
        var title = box.querySelector('.MuiListSubheader-root');
        var head = title ? title.cloneNode(false) : h('div', { style: 'padding:8px 16px;opacity:.7;font-weight:500' });
        head.removeAttribute('id');
        head.textContent = info.menuTitle;
        if (!info.menuNested) ul.appendChild(head);
        function row(entry) {
            var li = template.cloneNode(true);
            var a = li.querySelector('a');
            [li, a].forEach(function (e) {
                Array.prototype.slice.call(e.attributes).forEach(function (x) { if (/^(data-|id$|aria-current|target|rel)/.test(x.name)) e.removeAttribute(x.name); });
                e.classList.remove('Mui-selected', 'navMenuOption-selected');
            });
            a.setAttribute('href', entry.href);
            var text = a.querySelector('.MuiListItemText-primary') || a.querySelector('span:not(.material-icons)') || a.querySelector('p');
            if (text) text.textContent = entry.name;
            var place = a.querySelector('.MuiListItemIcon-root') || a.firstElementChild;
            if (place) place.replaceChildren(entry.picture ? entry.picture() : menuIcon(entry.icon || 'grid'));
            return li;
        }
        if (info.menuNested) {
            var parent = row({ name: info.menuTitle, href: '#', picture: null, icon: 'nest' });
            var link = parent.querySelector('a');
            var button = h('div', { 'class': link.className });
            button.append.apply(button, Array.prototype.slice.call(link.childNodes));
            link.replaceWith(button);
            ul.appendChild(parent);
            nest(ul, button);
        }
        entries.forEach(function (entry) {
            var li = row(entry), a = li.querySelector('a');
            mark(a);
            if (info.menuNested) li.classList.add('np-nested');
            a.addEventListener('click', function () {
                // Jellyfin closes its menu on any click in it. Closing it again would open it, so this only helps a menu that stayed.
                setTimeout(function () {
                    var shade = box.isConnected && getComputedStyle(box).visibility !== 'hidden' && box.querySelector('.MuiBackdrop-root');
                    if (shade && getComputedStyle(shade).opacity !== '0') shade.click();
                }, 500);
            });
            ul.appendChild(li);
        });
        // Nested, it's one more entry: below the libraries with Tabs and Menus, otherwise below Home and Favorites.
        if (info.menuNested && info.menuInLibraries && list.querySelector('a[href*="topParentId="],a[href*="parentId="]')) {
            list.after(ul);
            return;
        }
        var home = info.menuNested && box.querySelector('a[href="#/home"]');
        if (home && home.closest('ul')) {
            home.closest('ul').after(ul);
            return;
        }
        list.parentNode.insertBefore(ul, list.nextSibling);
        if (list.nextSibling === ul && box.querySelector('hr.MuiDivider-root')) {
            var line = box.querySelector('hr.MuiDivider-root').cloneNode(false);
            line.setAttribute(SECTION, '');
            ul.parentNode.insertBefore(line, ul);
        }
    }

    function menuIcon(name) {
        var i = icon(name);
        i.setAttribute('class', 'MuiSvgIcon-root MuiSvgIcon-fontSizeMedium');
        i.setAttribute('width', '24');
        i.setAttribute('height', '24');
        i.style.cssText = 'width:24px;height:24px;fill:currentColor';
        return i;
    }

    function addToClassic(drawer) {
        var after = drawer.querySelector('.libraryMenuOptions');
        var entries = menuEntries();
        if (!after || !entries.length) return;
        var glyph = function (name) { return h('span', { 'class': 'material-icons navMenuOptionIcon ' + name, 'aria-hidden': 'true' }); };
        var menu = h('div', { 'class': 'networkMenuOptions', 'data-np-menu': '' });
        if (info.menuNested) {
            var button = h('div', { 'class': 'navMenuOption lnkMediaFolder emby-button' }, glyph('subscriptions'), h('span', { 'class': 'navMenuOptionText', text: info.menuTitle }));
            menu.appendChild(button);
            nest(menu, button);
        } else {
            menu.appendChild(h('h3', { 'class': 'sidebarHeader', text: info.menuTitle }));
        }
        entries.forEach(function (entry) {
            var a = h('a', { 'class': 'navMenuOption lnkMediaFolder emby-button' + (info.menuNested ? ' np-nested' : ''), href: entry.href }, entry.picture ? entry.picture() : glyph('apps'), h('span', { 'class': 'navMenuOptionText', text: entry.name }));
            mark(a);
            menu.appendChild(a);
        });
        var home = info.menuNested && !info.menuInLibraries && drawer.querySelector('a.navMenuOption[href*="home"]');
        (home || after).after(menu);
    }

    function menus() {
        if (!info) return;
        var classic = document.querySelector('.mainDrawer');
        if (classic && !classic.querySelector('[' + SECTION + ']')) addToClassic(classic);
        Array.prototype.forEach.call(document.querySelectorAll('.MuiDrawer-root,[data-kefin-desktop-drawer]'), function (box) {
            if (box.querySelector('[' + SECTION + ']')) return;
            // Not the dashboard's menu: only the one with the libraries, or KefinTweaks' own.
            var library = box.querySelector('a[href*="topParentId="],a[href*="parentId="]');
            var list = library && library.closest('ul') || (box.querySelector('a[href="#/home"]') || {}).closest && box.querySelector('a[href="#/home"]').closest('ul');
            if (list) addToList(box, list);
        });
    }

    function clearMenus() {
        Array.prototype.forEach.call(document.querySelectorAll('[' + SECTION + ']'), function (e) { e.remove(); });
    }

    // ---- Rows of other add-ons on the home screen ----

    // KefinTweaks' rows with only TV networks. Its other rows of studios also hold film companies, so those stay and
    // their cards for a network open its page (see openFromCard).
    var KEFIN_ROWS = '[data-section-id="popularTVStudios"],[data-section-id="popularTVNetworks"]';
    var ROW_LENGTH = 20;
    var rowLook = '';

    // Jellyfin Enhanced's rows of networks and of film companies look the same. Only the first has several of these.
    var WELL_KNOWN = ['netflix', 'hbo', 'hulu', 'fx', 'amc', 'starz', 'showtime', 'bbc', 'the cw', 'nickelodeon'];

    function isEnhancedNetworks(section) {
        if (!section.querySelector('.je-recommendations-tile')) return false;
        return Array.prototype.filter.call(section.querySelectorAll('.je-tile-image'), function (tile) {
            var logo = tile.querySelector('img');
            return WELL_KNOWN.indexOf((logo ? logo.alt : tile.textContent).trim().toLowerCase()) >= 0;
        }).length >= 3;
    }

    function networkRow() {
        var tiles = info.networks.slice(0, ROW_LENGTH).map(function (n) {
            return h('a', { 'class': 'np-tile', href: networkHref(n), 'aria-label': n.name }, drawFace(h('span', { 'class': 'np-face' }), n));
        });
        tiles.push(h('a', { 'class': 'np-tile', href: allHref() }, h('span', { 'class': 'np-face np-face-all' }, h('span', { text: 'All Networks' }))));
        var made = row(info.menuTitle, tiles, allHref());
        made.classList.add('np-home', 'verticalSection');
        made.querySelector('h2').classList.add('sectionTitle', 'sectionTitle-cards');    // looks like the other rows, in every theme
        made.look = rowLook;
        return made;
    }

    // One row of ours after the first of "originals", which the stylesheet hides. Changes nothing when it's already right.
    function putRow(place, originals) {
        var ours = Array.prototype.filter.call(place.children, function (e) { return e.classList.contains('np-home'); });
        var first = originals[0];
        var keep = first && ours.filter(function (e) { return e.look === rowLook; })[0];
        ours.forEach(function (e) { if (e !== keep) e.remove(); });
        if (!first) return;
        if (!keep) keep = networkRow();
        if (first.nextElementSibling !== keep) first.after(keep);
        if (keep.style.order !== first.style.order) keep.style.order = first.style.order;
    }

    function homeRows() {
        var on = !!info && info.enabled && info.networks.length > 0;
        var kefin = on && info.replaceKefinTweaks, enhanced = on && info.replaceJellyfinEnhanced;
        var html = document.documentElement.classList;
        if (html.contains('np-for-kefin') !== !!kefin) html.toggle('np-for-kefin', !!kefin);
        var places = new Map();
        function add(place, original) {
            if (!places.has(place)) places.set(place, []);
            if (original) places.get(place).push(original);
        }
        Array.prototype.forEach.call(document.querySelectorAll('.np-home'), function (e) { add(e.parentNode); });
        if (kefin) Array.prototype.forEach.call(document.querySelectorAll(KEFIN_ROWS), function (e) { add(e.parentNode, e); });
        // Our section in Home Screen Sections (NetworkSection.cs).
        if (on) Array.prototype.forEach.call(document.querySelectorAll('.NetworkPagesRow'), function (e) { add(e.parentNode, e); });
        if (enhanced) Array.prototype.forEach.call(document.querySelectorAll('.je-reco-rows > .je-recommendations-section'), function (e) { if (isEnhancedNetworks(e)) add(e.parentNode, e); });
        if (places.size && on) look();
        places.forEach(function (originals, place) { putRow(place, originals); });
        headerTab();
    }

    // What our parts of the home screen are drawn from, to see when they are out of date.
    function look() {
        if (!rowLook) rowLook = JSON.stringify([info.enabled, info.menuTitle, info.networks]);
        return rowLook;
    }

    // The tab in the header: Tabs and Menus (or Custom Tabs) puts this empty element on the home screen, and all networks are drawn
    // in it. Changes nothing when it's already right.
    function headerTab() {
        Array.prototype.forEach.call(document.querySelectorAll('.networkPagesTab'), function (tab) {
            if (!info) { if (tab.look) { tab.look = ''; tab.npTop = null; tab.replaceChildren(); } return; }
            var find = tab.querySelector('.np-find');
            if (tab.look === look() || tab.look && find && (find.value || find === document.activeElement)) return;
            tab.look = rowLook;
            if (info.enabled) drawAll(tab); else tab.replaceChildren(h('p', { 'class': 'np-note', text: 'The network pages are turned off.' }));
        });
    }

    // A card for a network in one of KefinTweaks' mixed rows opens the network's page instead of Jellyfin's.
    function openFromCard(e) {
        if (!info || !info.enabled || !info.replaceKefinTweaks || e.defaultPrevented || e.button || e.ctrlKey || e.metaKey || e.shiftKey || e.altKey) return;
        var card = e.target.closest && e.target.closest('.homePage [data-section-id] .card');
        if (!card) return;
        var button = e.target.closest('button');
        if (button && button !== card) return;    // play, favourite, more
        var link = card.matches('a') ? card : card.querySelector('a[href*="details?id="]');
        var id = (/details\?id=([0-9a-f-]+)/i.exec(link && link.getAttribute('href') || '') || [])[1] || card.getAttribute('data-id') || '';
        id = id.replace(/-/g, '').toLowerCase();
        var network = id && info.networks.filter(function (n) { return n.studioIds.indexOf(id) >= 0; })[0];
        if (!network) return;
        e.preventDefault();
        e.stopPropagation();
        location.hash = networkHref(network);
    }

    // ---- Who is signed in ----

    var loading = '';
    var logoTries = 0;

    // The first time, the server looks the logos up while the names are shown.
    function moreLogos() {
        var user = userId;
        if (!user) return;
        call('NetworkPages/Networks').then(function (answer) {
            if (user !== userId || !answer.enabled || !info || !info.enabled) return;
            info.networks.forEach(function (n) { var now = answer.networks.filter(function (o) { return o.key === n.key; })[0]; if (now) { n.art = now.art; n.icon = now.icon; } });
            rowLook = '';
            homeRows();
            if (shown === '*' && !root.querySelector('.np-find:focus')) drawAll(root);
            if (answer.moreLogos && logoTries++ < 4) setTimeout(moreLogos, 4000);
        }).catch(function () { /* the names stay */ });
    }

    function refresh() {
        var a = api();
        var now = a ? a.getCurrentUserId() : '';
        if (!now) {
            if (userId || info || loading) { userId = ''; loading = ''; info = null; clearMenus(); homeRows(); hide(); }
            return;
        }
        if (now === userId || now === loading) return;
        if (userId) { info = null; clearMenus(); homeRows(); hide(); }
        loading = now;
        call('NetworkPages/Networks').then(function (answer) {
            if (loading !== now) return;    // someone else signed in meanwhile
            loading = '';
            userId = now;
            info = answer;
            last = null;
            rowLook = '';
            if (answer.moreLogos && logoTries++ < 4) setTimeout(moreLogos, 4000);
            menus();
            homeRows();
            route();
        }).catch(function () {
            // Tried again a little later, not on every check.
            setTimeout(function () { if (loading === now) loading = ''; }, 15000);
        });
    }

    function start() {
        document.head.appendChild(h('link', { rel: 'stylesheet', href: base + '/NetworkPages/Assets/client.css?v=' + version }));
        // Jellyfin changes pages without telling: its router uses pushState, which has no event of its own.
        ['pushState', 'replaceState'].forEach(function (name) {
            var original = history[name];
            history[name] = function () {
                var answer = original.apply(this, arguments);
                setTimeout(route, 0);
                return answer;
            };
        });
        window.addEventListener('popstate', function () { setTimeout(route, 0); });
        window.addEventListener('hashchange', route);
        // Menus are made when they open (newer layout, KefinTweaks) or after signing in (classic).
        var waiting = false;
        new MutationObserver(function () {
            if (waiting || !info) return;
            waiting = true;
            requestAnimationFrame(function () { waiting = false; menus(); });
        }).observe(document.body, { childList: true });
        // Straight away, so that the row that is replaced is never seen.
        new MutationObserver(function () { if (info) homeRows(); }).observe(document.body, { childList: true, subtree: true });
        document.addEventListener('click', openFromCard, true);
        setInterval(function () { refresh(); menus(); }, 1000);
        refresh();
    }

    if (document.body) start(); else document.addEventListener('DOMContentLoaded', start);
})();
