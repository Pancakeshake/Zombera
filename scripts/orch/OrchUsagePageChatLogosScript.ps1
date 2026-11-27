# OrchUsagePageChatLogosScript.ps1 - the page's provider-logo class helper, kept out of the near-limit chat script.

function Get-OrchUsageChatLogosScript {
    @'
(function () {
    "use strict";
    var FLAGS={claude:true,deepseek:true,codex:true,orch:true};
    try {
        var node=document.getElementById("orch-provider-logos");
        var parsed=JSON.parse(node.textContent);
        var keys=["claude","deepseek","codex","orch"];
        for (var i=0;i<keys.length;i++) {
            var k=keys[i];
            if (parsed && parsed[k] === false) { FLAGS[k]=false; }
        }
    } catch (err) {}
    function classFor(driver,root) {
        driver=String(driver == null ? "" : driver).toLowerCase();
        if (driver !== "claude" && driver !== "deepseek" && driver !== "orch" && driver !== "qwen" && driver !== "codex" && driver !== "antigravity") {
            driver="claude";
        }
        if (root === true) {
            return FLAGS.orch !== false ? " provider-logo provider-root" : "";
        }
        if ((driver === "claude" || driver === "deepseek") && FLAGS[driver] !== false) {
            return " provider-logo ico ico-"+driver;
        }
        if (driver === "codex" && FLAGS.codex !== false) { return " provider-logo provider-codex"; }
        return "";
    }
    window.__ORCH_PROVIDER_LOGO_CLASS__=classFor;
}());
'@
}
