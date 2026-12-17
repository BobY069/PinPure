(() => {
    if (window !== window.top || !['www.posemaniacs.com', 'posemaniacs.com'].includes(location.hostname)) return;
    let space = false, drag = null;
    const viewer = () => location.pathname.includes('/tools/viewer/poses/') &&
        document.querySelector('#canvas-wrapper #canvas canvas');
    function consume(event) {
        event.preventDefault();
        event.stopImmediatePropagation();
    }
    // Route wheel input to the open drawer, including at either end of a preset row.
    window.addEventListener('wheel', e => {
        if (e.ctrlKey || !location.pathname.includes('/tools/viewer/poses/')) return;
        const drawer = e.target.closest?.('#canvas-wrapper > div:has(> div > [aria-label="close drawer button"])');
        if (!drawer) return;
        const body = drawer.children[1];
        const strip = drawer.querySelector('.react-horizontal-scrolling-menu--scroll-container');
        const horizontal = strip && strip.scrollWidth > strip.clientWidth &&
            (strip.closest('.flex')?.contains(e.target) || strip.contains(e.target) ||
             !body || body.scrollHeight <= body.clientHeight);
        const area = horizontal ? strip : body;
        if (!area) return;
        consume(e);
        const delta = horizontal && Math.abs(e.deltaX) > Math.abs(e.deltaY) ? e.deltaX : e.deltaY;
        const unit = e.deltaMode === 1 ? 16 : e.deltaMode === 2 ?
            (horizontal ? area.clientWidth : area.clientHeight) : 1;
        if (horizontal) area.scrollLeft += delta * unit;
        else area.scrollTop += delta * unit;
    }, {capture: true, passive: false});
    // A viewer can recognize two taps before the browser emits dblclick.
    // Start rotation only after movement, replaying the original starting point.
    let pending = null, replay = null;
    // Group quick mouse strokes into one camera gesture. A lifted mouse can
    // be repositioned freely without moving the camera's virtual pointer.
    let rotation = null;
    function finishRotation() {
        const r = rotation;
        if (!r) return;
        rotation = null;
        clearTimeout(r.timer);
        r.target.dispatchEvent(new PointerEvent('pointerup', {
            pointerType: 'mouse', isPrimary: true, pointerId: r.id, button: 0, buttons: 0,
            clientX: r.x, clientY: r.y, bubbles: true, cancelable: true
        }));
    }
    function moveRotation(e) {
        const r = rotation;
        // Pointer capture keeps delivering deltas outside the WebView.
        const dx = e.clientX - r.lastX, dy = e.clientY - r.lastY;
        r.lastX = e.clientX;
        r.lastY = e.clientY;
        consume(e);
        r.x += dx;
        r.y += dy;
        replay = new PointerEvent('pointermove', {
            pointerType: 'mouse', pointerId: r.id, isPrimary: true, button: -1, buttons: 1,
            bubbles: true, cancelable: true, clientX: r.x, clientY: r.y,
            movementX: dx, movementY: dy, pressure: e.pressure
        });
        try { r.target.dispatchEvent(replay); }
        finally { replay = null; }
    }
    // WebView2 sends boundary events on capture handoff and between strokes.
    // Do not let these tear down the viewer's still-active camera gesture.
    for (const type of ['pointerout', 'pointerleave', 'mouseout', 'mouseleave']) {
        window.addEventListener(type, e => {
            if (!rotation && !pending) return;
            if (e.target === window || e.target === document || e.target === document.documentElement ||
                e.target === document.body || e.target.closest?.('#canvas-wrapper'))
                e.stopImmediatePropagation();
        }, true);
    }
    function guardReset(e) {
        if (e.button !== 0 || e.shiftKey || e.pointerType === 'touch') return;
        if (e.target.closest?.('#canvas-wrapper #canvas') && viewer()) consume(e);
    }
    for (const type of ['mousedown', 'mouseup', 'click', 'dblclick'])
        window.addEventListener(type, guardReset, true);
    // Keep the original pointer so the viewer can capture it for its right-drag pan.
    function panEvent(e) {
        const moving = e.type.endsWith('move');
        const released = e.type.endsWith('up') || e.type === 'pointercancel';
        Object.defineProperties(e, {
            button: {value: moving ? e.button : 2, configurable: true},
            buttons: {value: released ? 0 : 2, configurable: true},
            which: {value: 3, configurable: true}
        });
    }
    function end(interrupted = true) {
        const previous = drag;
        drag = null;
        if (previous?.pan && interrupted && previous.canvas.isConnected) {
            previous.canvas.dispatchEvent(new PointerEvent('pointerup', {
                bubbles: true, pointerId: previous.id, pointerType: previous.type, isPrimary: true,
                clientX: previous.x, clientY: previous.y, button: 2, buttons: 0
            }));
        }
        if (previous?.canvas.hasPointerCapture(previous.id))
            previous.canvas.releasePointerCapture(previous.id);
    }
    function reset() { pending = null; space = false; finishRotation(); end(); }
    window.addEventListener('blur', reset);
    window.addEventListener('pagehide', reset);
    document.addEventListener('visibilitychange', reset);
    window.addEventListener('keydown', e => {
        if (e.code !== 'Space' || e.altKey || e.metaKey || !viewer()) return;
        if (e.target.isContentEditable || e.target.closest('input,textarea,select,[role="textbox"]')) return;
        if (!e.ctrlKey && e.target.closest('button,[role="button"]')) return;
        finishRotation();
        space = true;
        consume(e);
    }, true);
    window.addEventListener('keyup', e => {
        if (e.code === 'Space' && space) {
            reset();
            consume(e);
        } else if (e.key === 'Control' && !drag?.pan) end();
    }, true);
    window.addEventListener('pointerdown', e => {
        if (e === replay) return;
        if (rotation && (rotation.id !== e.pointerId || e.button !== 0 || space ||
            e.shiftKey || e.ctrlKey || e.altKey || e.metaKey || e.target !== rotation.target))
            finishRotation();
        if (drag || e.button !== 0 || !e.isPrimary || e.pointerType === 'touch') return;
        const canvas = viewer();
        if (!canvas || !e.target.closest('#canvas-wrapper #canvas')) return;
        pending = null;
        if (!space) {
            if (e.shiftKey || e.ctrlKey || e.altKey || e.metaKey) return;
            pending = { target: e.target, down: new PointerEvent('pointerdown', e) };
            if (rotation) clearTimeout(rotation.timer);
            consume(e);
            if (e.isTrusted) e.target.setPointerCapture(e.pointerId);
            return;
        }
        drag = { canvas, id: e.pointerId, x: e.clientX, y: e.clientY, pan: !e.ctrlKey, type: e.pointerType };
        if (drag.pan) return panEvent(e);
        consume(e);
        if (e.isTrusted) canvas.setPointerCapture(e.pointerId);
    }, true);
    window.addEventListener('pointermove', e => {
        if (e === replay) return;
        if (pending?.down.pointerId === e.pointerId) {
            const {target, down} = pending;
            if (!(e.buttons & 1) || !target.isConnected) { pending = null; finishRotation(); return; }
            if (Math.hypot(e.clientX - down.clientX, e.clientY - down.clientY) < 3) return consume(e);
            pending = null;
            if (!rotation) {
                if (e.pointerType === 'mouse')
                    rotation = { target, id: e.pointerId, x: down.clientX, y: down.clientY };
                replay = down;
                try { target.dispatchEvent(down); }
                finally { replay = null; }
            }
            if (rotation) {
                rotation.lastX = down.clientX;
                rotation.lastY = down.clientY;
                rotation.paused = false;
            }
        }
        if (rotation?.id === e.pointerId) {
            if (!rotation.target.isConnected) return finishRotation();
            if (rotation.paused) {
                if (e.target === rotation.target) consume(e);
                return;
            }
            if (!(e.buttons & 1)) return finishRotation();
            return moveRotation(e);
        }
        if (!drag || e.pointerId !== drag.id) return;
        if (!(e.buttons & 1) || !drag.canvas.isConnected) return end();
        if (drag.pan) {
            drag.x = e.clientX;
            drag.y = e.clientY;
            return panEvent(e);
        }
        if (!e.ctrlKey) return end();
        consume(e);
        // Send ordinary wheel steps to the site's camera, never Ctrl+wheel page zoom.
        const steps = Math.trunc((e.clientX - drag.x) / 12);
        if (!steps) return;
        drag.x += steps * 12;
        const canvas = drag.canvas;
        for (let i = 0; i < Math.min(4, Math.abs(steps)); i++) {
            canvas.dispatchEvent(new WheelEvent('wheel', {
                bubbles: true, cancelable: true, view: window,
                clientX: e.clientX, clientY: e.clientY, deltaY: -100 * Math.sign(steps)
            }));
        }
    }, true);
    for (const type of ['pointerup', 'pointercancel', 'lostpointercapture']) {
        window.addEventListener(type, e => {
            // Capture can transfer from the canvas to the viewer container
            // during a drag. That handoff is not a physical mouse release.
            if (type === 'lostpointercapture' && rotation?.id === e.pointerId) {
                consume(e);
                return;
            }
            if (type === 'lostpointercapture' && drag?.id === e.pointerId &&
                e.target.closest?.('#canvas')?.hasPointerCapture(e.pointerId)) return;
            if (rotation?.id === e.pointerId) {
                consume(e);
                pending = null;
                if (type !== 'pointerup') return finishRotation();
                rotation.paused = true;
                rotation.timer = setTimeout(finishRotation, 480);
                return;
            }
            if (pending?.down.pointerId === e.pointerId) {
                pending = null;
                consume(e);
                return;
            }
            if (drag?.id !== e.pointerId) return;
            if (drag.pan) {
                if (type !== 'lostpointercapture') panEvent(e);
                end(type === 'lostpointercapture');
            } else {
                consume(e);
                end();
            }
        }, true);
    }
})();
