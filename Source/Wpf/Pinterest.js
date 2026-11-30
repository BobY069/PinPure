(() => {
    if (window.top !== window || !/(^|\.)pinterest\.com$/i.test(location.hostname)) return;
    let blockOwnDrop = false;
    let nativePinDrag = false;
    let rightHoldTimer;
    let copiedPinPage = false;
    let heldRightPin;
    let rightDrag = false;
    let penDrag = false;
    let penPanOverrides = [];

    function isPinImage(image) {
        if (!(image instanceof HTMLImageElement)) return false;
        const source = image.currentSrc || image.src;
        return !!source && /(^|\.)pinimg\.com$/i.test(new URL(source, location.href).hostname);
    }

    function findPin(target) {
        if (isPinImage(target)) return target;
        const image = target?.closest?.('a')?.querySelector('img');
        return isPinImage(image) ? image : null;
    }

    function largestPinImage(image, width) {
        let best = image.currentSrc || image.src;
        if (new URL(best, location.href).pathname.startsWith('/originals/')) return best;
        let score = 0;
        for (const entry of (image.getAttribute?.('srcset') || '').split(',')) {
            const match = entry.trim().match(/^(\S+)\s+([\d.]+)(w|x)$/);
            if (!match) continue;
            const url = new URL(match[1], location.href);
            if (url.protocol !== 'https:' || !/(^|\.)pinimg\.com$/i.test(url.hostname)) continue;
            const size = Number(match[2]) * (match[3] === 'x' ? width : 1);
            if (size > score) { best = url.href; score = size; }
        }
        return best;
    }

    function resolveRightPin(event) {
        const stack = [event.target, ...(document.elementsFromPoint?.(event.clientX, event.clientY) || [])];
        for (const target of stack) {
            if (!target) continue;
            const anchor = target.closest?.('a[href*="/pin/"]');
            const card = target.closest?.('[data-test-id="pin"], [data-test-id="pinWrapper"], [data-test-id="pinrep"]');
            const images = isPinImage(target) ? [target] : [
                ...(anchor?.querySelectorAll('img') || []), ...(card?.querySelectorAll('img') || [])
            ];
            for (const image of images) {
                if (!isPinImage(image)) continue;
                const rect = image.getBoundingClientRect();
                if (rect.width < 90 || rect.height < 70 || event.clientX < rect.left ||
                    event.clientX > rect.right || event.clientY < rect.top || event.clientY > rect.bottom) continue;
                return { target: image, url: largestPinImage(image, rect.width) };
            }
        }
        return null;
    }

    function startRightFileDrag() {
        if (!heldRightPin || rightDrag) return;
        clearTimeout(rightHoldTimer);
        rightDrag = true;
        blockOwnDrop = true;
        try {
            if (heldRightPin.target.hasPointerCapture?.(heldRightPin.pointerId)) {
                heldRightPin.target.releasePointerCapture(heldRightPin.pointerId);
            }
        } catch {}
        penDrag = heldRightPin.pen;
        const image = heldRightPin.target;
        window.chrome.webview.postMessage({ action: 'drag-pin-file', url: image.currentSrc || image.src, pen: penDrag });
    }

    window.addEventListener('contextmenu', (event) => {
        if (event.button === 2 && (copiedPinPage || rightDrag)) {
            event.preventDefault();
            event.stopImmediatePropagation();
            return;
        }
        if (event.button !== 2 || event.shiftKey || !window.chrome?.webview) return;
        const pin = resolveRightPin(event);
        if (pin) {
            event.preventDefault();
            event.stopImmediatePropagation();
            window.chrome.webview.postMessage({ action: 'copy-pin-link', url: pin.url });
            return;
        }
        const image = findPin(event.target);
        if (!image) return;
        const url = new URL(image.currentSrc || image.src, location.href);
        if (url.protocol !== 'https:') return;
        url.pathname = url.pathname.replace(/^\/(?:\d+x\d*|\d+x_RS)\/(?=(?:[a-f\d]{2}\/){3}[a-f\d]{32}\.\w+$)/i, '/originals/');
        event.preventDefault();
        event.stopImmediatePropagation();
        window.chrome.webview.postMessage({ action: 'copy-pin-link', url: url.href });
    }, true);

    function restorePenPanning() {
        for (const { style, value, priority } of penPanOverrides) {
            if (value) style.setProperty('touch-action', value, priority);
            else style.removeProperty('touch-action');
        }
        penPanOverrides = [];
    }

    function preparePenPanning(event) {
        const image = findPin(event.target) || resolveRightPin(event)?.target;
        const targets = image ? [...new Set([event.target, image])].filter(element => element?.style) : [];
        if (targets.length === penPanOverrides.length && targets.every((element, i) => element.style === penPanOverrides[i].style))
            return;
        restorePenPanning();
        penPanOverrides = targets.map(({ style }) => ({
            style,
            value: style.getPropertyValue('touch-action'),
            priority: style.getPropertyPriority('touch-action')
        }));
        for (const { style } of penPanOverrides) style.setProperty('touch-action', 'none', 'important');
    }

    window.addEventListener('pointerdown', (event) => {
        blockOwnDrop = false;
        nativePinDrag = false;
        clearTimeout(rightHoldTimer);
        copiedPinPage = false;
        heldRightPin = null;
        rightDrag = false;
        restorePenPanning();
        if (event.button === 2 || (event.pointerType === 'pen' && (event.buttons & 2))) armRightPin(event);
    }, true);

    function armRightPin(event) {
        if (!(event.buttons & 2) && event.button !== 2) return;
        if (event.shiftKey || heldRightPin || !window.chrome?.webview) return;
        rightDrag = false;
        copiedPinPage = false;
        const pin = resolveRightPin(event);
        if (!pin) return;
        heldRightPin = { ...pin, pointerId: event.pointerId, x: event.clientX, y: event.clientY, pen: event.pointerType === 'pen' };
        if (heldRightPin.pen) preparePenPanning(event);
        try { pin.target.setPointerCapture?.(event.pointerId); } catch {}
        window.chrome.webview.postMessage({ action: 'prepare-pin-image-link', url: pin.url });
        if (heldRightPin.pen) window.chrome.webview.postMessage({ action: 'prepare-pen-file', url: pin.target.currentSrc || pin.target.src });
        rightHoldTimer = setTimeout(() => {
            copiedPinPage = true;
            window.chrome.webview.postMessage({ action: 'copy-pin-link', url: pin.url });
        }, 380);
    }
    window.addEventListener('mousedown', armRightPin, true);
    window.addEventListener('pointermove', (event) => {
        if (event.pointerType === 'pen' && (event.buttons & 2) && !rightDrag) armRightPin(event);
        followRightPin(event);
    }, true);

    function followRightPin(event) {
        if (!heldRightPin || !(event.buttons & 2)) return;
        const threshold = 4 / (window.devicePixelRatio || 1);
        if (Math.hypot(event.clientX - heldRightPin.x, event.clientY - heldRightPin.y) >= threshold) startRightFileDrag();
    }
    window.addEventListener('mousemove', followRightPin, true);
    function releasePenDrag(event) {
        if (event.pointerType !== 'pen' || !penDrag) return;
        penDrag = false;
        window.chrome?.webview?.postMessage({ action: 'end-pen-drag' });
    }
    window.addEventListener('pointerup', (event) => {
        releasePenDrag(event);
        restorePenPanning();
        clearTimeout(rightHoldTimer);
        heldRightPin = null;
        blockOwnDrop = false;
    }, true);
    window.addEventListener('mouseup', (event) => {
        if (event.button === 2) { clearTimeout(rightHoldTimer); heldRightPin = null; }
    }, true);
    window.addEventListener('pointercancel', (event) => {
        releasePenDrag(event);
        if (event.pointerType !== 'mouse') restorePenPanning();
        clearTimeout(rightHoldTimer);
        heldRightPin = null;
    }, true);
    window.addEventListener('blur', () => {
        clearTimeout(rightHoldTimer);
        restorePenPanning();
    });
    window.addEventListener('pinpure-finish-file-drag', () => { blockOwnDrop = false; penDrag = false; });
    for (const name of ['dragenter', 'dragover', 'drop']) {
        window.addEventListener(name, (event) => {
            if (!blockOwnDrop && !nativePinDrag) return;
            event.stopImmediatePropagation();
            if (name === 'drop') event.preventDefault();
        }, true);
    }
    window.addEventListener('dragstart', (event) => {
        if (!heldRightPin && !rightDrag) {
            // Let WebView2 start its normal drag, then block Pinterest's in-page drop target.
            nativePinDrag = Boolean(findPin(event.target));
            return;
        }
        event.preventDefault();
        event.stopImmediatePropagation();
        startRightFileDrag();
    }, true);

    window.addEventListener('dragend', () => { nativePinDrag = false; }, true);

    function hideScrollbars() {
        const style = document.createElement('style');
        style.textContent = `
            * { scrollbar-width: none !important; }
            *::-webkit-scrollbar { display: none !important; }
            html:not([data-pureref-show-nav]) :is(
                #VerticalNavContent,
                [data-test-id="vertical-nav"],
                [data-test-id="vertical-nav-container"],
                [data-test-id="mobile-nav"],
                [data-test-id="bottom-nav"],
                [data-test-id="global-navigation"]
            ) { display: none !important; }
        `;
        document.documentElement.append(style);
        window.addEventListener('pureref-pinterest-navigation', (event) => {
            document.documentElement.toggleAttribute('data-pureref-show-nav', event.detail === true);
        });
    }
    if (document.documentElement) hideScrollbars();
    else document.addEventListener('DOMContentLoaded', hideScrollbars, { once: true });

    document.addEventListener('pointerover', (event) => {
        const image = event.target;
        if (!isPinImage(image) || image.getBoundingClientRect().width < 90) return;
        for (const element of [image, image.closest('a[title]')]) {
            if (element?.hasAttribute('title')) element.removeAttribute('title');
        }
    }, true);
})();
