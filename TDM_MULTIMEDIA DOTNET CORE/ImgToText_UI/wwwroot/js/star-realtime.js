// STAR COMMAND CENTER 3.0 - Shared SignalR Real-Time Telemetry Client
window.StarRealtime = (() => {
    let connection = null;
    let state = 'Disconnected';
    const pageSubscriptions = [];
    const stateListeners = new Set();

    function notifyState(next) {
        state = next;
        stateListeners.forEach(fn => {
            try { fn(next); } catch { }
        });
    }

    function onStateChange(fn) {
        stateListeners.add(fn);
        fn(state);
        return () => stateListeners.delete(fn);
    }

    async function ensureConnected() {
        if (typeof signalR === 'undefined') {
            notifyState('SignalRUnavailable');
            return null;
        }
        if (connection && connection.state === signalR.HubConnectionState.Connected) {
            return connection;
        }
        if (!connection) {
            const hubUrl = `${StarClient.getApiBase()}/detectionHub`;
            connection = new signalR.HubConnectionBuilder()
                .withUrl(hubUrl)
                .withAutomaticReconnect([0, 2000, 5000, 10000])
                .build();

            connection.onreconnecting(() => notifyState('Reconnecting'));
            connection.onreconnected(() => notifyState('Connected'));
            connection.onclose(() => notifyState('Disconnected'));
        }

        if (connection.state === signalR.HubConnectionState.Disconnected) {
            try {
                await connection.start();
                notifyState('Connected');
            } catch {
                notifyState('Disconnected');
            }
        }
        return connection;
    }

    async function subscribe(eventName, handler) {
        const conn = await ensureConnected();
        if (!conn) return;
        conn.on(eventName, handler);
        pageSubscriptions.push({ eventName, handler });
    }

    function clearPageSubscriptions() {
        if (!connection) {
            pageSubscriptions.length = 0;
            return;
        }
        while (pageSubscriptions.length > 0) {
            const { eventName, handler } = pageSubscriptions.pop();
            try { connection.off(eventName, handler); } catch { }
        }
    }

    return {
        ensureConnected,
        subscribe,
        clearPageSubscriptions,
        onStateChange,
        getState: () => state
    };
})();
