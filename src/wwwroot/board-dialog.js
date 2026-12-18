// Native top-layer dialog stays above the board, including browser fullscreen.
export function open(dialog, reference) {
    if (!dialog?.isConnected) return { close() {} };
    const trigger = document.querySelector('.board-tile.is-selected') || document.activeElement;
    let closed = false;
    let backdropPointer = false;
    const dismiss = () => {
        if (!closed) void reference.invokeMethodAsync('DismissAsync');
    };
    const cancel = event => { event.preventDefault(); dismiss(); };
    const outside = event => {
        const rect = dialog.getBoundingClientRect();
        return event.target === dialog && (event.clientX < rect.left || event.clientX > rect.right ||
            event.clientY < rect.top || event.clientY > rect.bottom);
    };
    const pointerDown = event => { backdropPointer = outside(event); };
    const click = event => { if (backdropPointer && outside(event)) dismiss(); backdropPointer = false; };
    // Native <dialog> can tab into the browser chrome at the edges. Recompute
    // the endpoints when the contacts or confirmation controls change.
    const cycleFocus = event => {
        if (event.key !== 'Tab' || event.defaultPrevented || event.ctrlKey || event.altKey || event.metaKey) return;
        const items = [...dialog.querySelectorAll('button, a[href], input, textarea, select, summary, [tabindex]')]
            .filter(item => item.tabIndex >= 0 && !item.matches(':disabled') && !item.closest('[inert]')
                && item.getClientRects().length && getComputedStyle(item).visibility === 'visible');
        const edge = event.shiftKey ? items[0] : items.at(-1);
        if (edge && document.activeElement === edge) {
            event.preventDefault();
            (event.shiftKey ? items.at(-1) : items[0]).focus();
        }
    };
    dialog.addEventListener('keydown', cycleFocus);
    dialog.addEventListener('cancel', cancel);
    dialog.addEventListener('pointerdown', pointerDown);
    dialog.addEventListener('click', click);
    dialog.showModal();
    return {
        close() {
            if (closed) return;
            closed = true;
            dialog.removeEventListener('keydown', cycleFocus);
            dialog.removeEventListener('cancel', cancel);
            dialog.removeEventListener('pointerdown', pointerDown);
            dialog.removeEventListener('click', click);
            dialog.close();
            if (trigger?.isConnected) trigger.focus({ preventScroll: true });
        }
    };
}
