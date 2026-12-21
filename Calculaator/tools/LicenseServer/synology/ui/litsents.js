// Calculaator litsents 1.4.0 (Jüri 09.11): DSM-i rakenduseaken, mille sees on litsentsihaldus (iframe samast DSM-i päritolust).
// Nii avaneb haldus DSM-i sees ka QuickConnecti kaudu; API käib läbi api.cgi (DSM-i administraatori kontroll).
Ext.namespace("SYNO.SDS.CalculaatorLicense.Utils");

Ext.define("SYNO.SDS.CalculaatorLicense.Application", {
    extend: "SYNO.SDS.AppInstance",
    appWindowName: "SYNO.SDS.CalculaatorLicense.MainWindow",
    constructor: function() {
        this.callParent(arguments);
    }
});

Ext.define("SYNO.SDS.CalculaatorLicense.MainWindow", {
    extend: "SYNO.SDS.AppWindow",
    constructor: function(a) {
        this.appInstance = a.appInstance;
        SYNO.SDS.CalculaatorLicense.MainWindow.superclass.constructor.call(this, Ext.apply({
            layout: "fit",
            resizable: true,
            cls: "syno-app-win",
            maximizable: true,
            minimizable: true,
            width: 1180,
            height: 800,
            html: SYNO.SDS.CalculaatorLicense.Utils.getMainHtml()
        }, a));
    },
    onOpen: function() {
        SYNO.SDS.CalculaatorLicense.MainWindow.superclass.onOpen.apply(this, arguments);
    },
    onRequest: function(a) {
        SYNO.SDS.CalculaatorLicense.MainWindow.superclass.onRequest.call(this, a);
    },
    onClose: function() {
        SYNO.SDS.CalculaatorLicense.MainWindow.superclass.onClose.apply(this, arguments);
        this.doClose();
        return true;
    }
});

Ext.apply(SYNO.SDS.CalculaatorLicense.Utils, function() {
    return {
        getMainHtml: function() {
            // Ajatempel väldib vana lehe vahemälu pärast paketi uuendust.
            return '<iframe src="webman/3rdparty/CalculaatorLicense/index.html?_ts=' + new Date().getTime() +
                '" title="Calculaator litsents" style="width: 100%; height: 100%; border: none; margin: 0"></iframe>';
        }
    };
}());
