function Get-OrchUsageChatSidebarCss {
    return @'
.chat-view{--chat-sidebar-w:250px}
.chat-sidebar{position:relative}
.chat-sidebar-resizer{position:absolute;top:0;right:-3px;bottom:0;z-index:7;width:6px;cursor:col-resize;touch-action:none;user-select:none;-webkit-user-select:none;background:transparent;border:0;padding:0}
.chat-sidebar-resizer::before{content:"";position:absolute;top:0;bottom:0;left:2px;width:2px;background:transparent;border-radius:1px;pointer-events:none}
.chat-sidebar-resizer:hover::before{background:var(--accent)}
.chat-sidebar-resizer:focus-visible::before{background:var(--accent)}
.chat-sidebar-resizer[data-dragging="true"]::before{background:var(--accent)}
.chat-sidebar-resizer:focus-visible{outline:2px solid var(--accent);outline-offset:2px}
.chat-view.chat-sidebar-resizing,.chat-view.chat-sidebar-resizing *{cursor:col-resize!important;user-select:none!important}
@media (max-width:980px){
.chat-view{--chat-sidebar-w:218px}
}
@media (max-width:760px){
.chat-sidebar-resizer{display:none!important}
}
.chat-view.chat-sidebar-collapsed .chat-sidebar{display:none}
.chat-view.chat-sidebar-collapsed .chat-main{grid-column:1/span 2}
.chat-view.chat-sidebar-collapsed .chat-menu{display:inline-flex;width:auto;padding:0 8px}
@media (max-width:760px){
.chat-view.chat-sidebar-collapsed .chat-main{grid-column:auto}
.chat-view.chat-sidebar-collapsed .chat-sidebar{display:none}
.chat-view.chat-sidebar-collapsed.chat-sidebar-open .chat-sidebar{display:flex}
.chat-view.chat-sidebar-collapsed .chat-menu{width:28px;padding:0}
}
'@
}
