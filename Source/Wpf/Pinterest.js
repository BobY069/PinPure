(() => {
    if (window.top !== window || !/(^|\.)pinterest\.com$/i.test(location.hostname)) return;
    let timer, active, preview;
    let heldPin;
    let requestedDrag = false;
    let blockOwnDrop = false;
    let rightHoldTimer;
    let copiedPinPage = false;
    let heldRightPin;
    let rightLinkDrag = false;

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

    function startFileDrag(image) {
        if (requestedDrag || !window.chrome?.webview) return;
        requestedDrag = true;
        blockOwnDrop = true;
        clearPreview();
        window.chrome.webview.postMessage({ action: 'drag-pin-file', url: image.currentSrc || image.src });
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

    function startLinkDrag() {
        if (!heldRightPin || rightLinkDrag) return;
        clearTimeout(rightHoldTimer);
        rightLinkDrag = true;
        blockOwnDrop = true;
        try {
            if (heldRightPin.target.hasPointerCapture?.(heldRightPin.pointerId)) {
                heldRightPin.target.releasePointerCapture(heldRightPin.pointerId);
            }
        } catch {}
        clearPreview();
        window.chrome.webview.postMessage({ action: 'drag-pin-image-link', url: heldRightPin.url });
    }

    window.addEventListener('contextmenu', (event) => {
        if (event.button === 2 && (copiedPinPage || rightLinkDrag)) {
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

    window.addEventListener('pointerdown', (event) => {
        requestedDrag = false;
        blockOwnDrop = false;
        heldPin = null;
        clearTimeout(rightHoldTimer);
        copiedPinPage = false;
        heldRightPin = null;
        rightLinkDrag = false;
        if ((event.button !== 0 && event.button !== 2) || event.pointerType !== 'mouse') return;
        if (event.button === 0) {
            const image = findPin(event.target);
            if (!image) return;
            heldPin = { image, x: event.clientX, y: event.clientY };
        } else armRightPin(event);
    }, true);
    function armRightPin(event) {
        if (event.button !== 2 || event.shiftKey || heldRightPin || !window.chrome?.webview) return;
        rightLinkDrag = false;
        copiedPinPage = false;
        const pin = resolveRightPin(event);
        if (!pin) return;
        heldRightPin = { ...pin, pointerId: event.pointerId, x: event.clientX, y: event.clientY };
        try { pin.target.setPointerCapture?.(event.pointerId); } catch {}
        window.chrome.webview.postMessage({ action: 'prepare-pin-image-link', url: pin.url });
        rightHoldTimer = setTimeout(() => {
            copiedPinPage = true;
            clearPreview();
            window.chrome.webview.postMessage({ action: 'copy-pin-link', url: pin.url });
        }, 380);
    }
    window.addEventListener('mousedown', armRightPin, true);
    window.addEventListener('pointermove', (event) => {
        const threshold = 6 / (window.devicePixelRatio || 1);
        if (heldPin && (event.buttons & 1) &&
            Math.hypot(event.clientX - heldPin.x, event.clientY - heldPin.y) >= threshold) {
            startFileDrag(heldPin.image);
        }
        followRightPin(event);
    }, true);
    function followRightPin(event) {
        if (!heldRightPin || !(event.buttons & 2)) return;
        const threshold = 4 / (window.devicePixelRatio || 1);
        if (Math.hypot(event.clientX - heldRightPin.x, event.clientY - heldRightPin.y) >= threshold) startLinkDrag();
    }
    window.addEventListener('mousemove', followRightPin, true);
    window.addEventListener('pointerup', () => { clearTimeout(rightHoldTimer); heldPin = null; heldRightPin = null; blockOwnDrop = false; }, true);
    window.addEventListener('mouseup', (event) => {
        if (event.button === 2) { clearTimeout(rightHoldTimer); heldRightPin = null; }
    }, true);
    window.addEventListener('pointercancel', () => { clearTimeout(rightHoldTimer); heldPin = null; heldRightPin = null; }, true);
    window.addEventListener('blur', () => clearTimeout(rightHoldTimer));
    window.addEventListener('pinpure-finish-file-drag', () => { blockOwnDrop = false; });
    for (const name of ['dragenter', 'dragover', 'drop']) {
        window.addEventListener(name, (event) => {
            if (!blockOwnDrop) return;
            event.stopImmediatePropagation();
            if (name === 'drop') event.preventDefault();
        }, true);
    }
    window.addEventListener('dragstart', (event) => {
        if (heldRightPin || rightLinkDrag) {
            event.preventDefault();
            event.stopImmediatePropagation();
            startLinkDrag();
            return;
        }
        const image = heldPin?.image || findPin(event.target);
        if (!image || !window.chrome?.webview) return;
        event.preventDefault();
        event.stopImmediatePropagation();
        startFileDrag(image);
    }, true);
    window.addEventListener('click', (event) => {
        if (!requestedDrag || event.button !== 0) return;
        requestedDrag = false;
        event.preventDefault();
        event.stopImmediatePropagation();
    }, true);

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

    function clearPreview() {
        clearTimeout(timer);
        preview?.remove();
        preview = null;
        active = null;
    }

    function showPreview(image) {
        if (active !== image || !image.isConnected) return;
        preview = document.createElement('img');
        preview.id = 'pureref-pin-preview';
        preview.src = image.currentSrc || image.src;
        preview.alt = '';
        preview.setAttribute('aria-hidden', 'true');
        preview.style.cssText = 'position:fixed;inset:8px;width:calc(100% - 16px);height:calc(100% - 16px);object-fit:contain;z-index:2147483647;background:#18191b;border-radius:6px;pointer-events:none;';
        document.documentElement.append(preview);
    }

    document.addEventListener('pointerover', (event) => {
        const image = event.target;
        if (!isPinImage(image) || image === active || image.getBoundingClientRect().width < 90) return;
        for (const element of [image, image.closest('a[title]')]) {
            if (element?.hasAttribute('title')) element.removeAttribute('title');
        }
        clearPreview();
        active = image;
        timer = setTimeout(() => showPreview(image), 550);
    }, true);
    document.addEventListener('pointerout', (event) => {
        if (event.target === active) clearPreview();
    }, true);
    for (const name of ['pointerdown', 'wheel', 'scroll', 'dragstart', 'contextmenu']) {
        document.addEventListener(name, clearPreview, { capture: true, passive: true });
    }
    document.addEventListener('keydown', (event) => { if (event.key === 'Escape') clearPreview(); }, true);
    window.addEventListener('blur', clearPreview);
})();
