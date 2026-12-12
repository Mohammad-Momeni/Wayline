"""Optional desktop editor and session controller."""

import json
import time
from pathlib import Path
from queue import Empty, Queue
from threading import Thread
import tkinter as tk
from tkinter import filedialog, messagebox, simpledialog, ttk
from uuid import uuid4


class WaylineWindow:
    def __init__(self, root, client):
        self.root = root
        self.client = client
        self.profiles = client.load()
        self.events = Queue()
        self.child = None
        self.sessions={}
        self.traffic_samples={}
        self.monitor_enabled=True
        self.shortcut_bindings=[]
        self.connection_generation=0
        self.session_info={}
        self.closing = False
        self.fingerprint = ""
        self.once_fingerprint=""
        self.retry_certificate=False
        self.fields = {}
        self.runtime_fields=[]
        self.hop_data = {"before": [], "after": []}
        self.hop_boxes = {}
        self.app_paths=[]
        self.xray_data=[]
        self.selected_xray=None
        self.library_busy=False
        self.selected_subscription="*"
        self.syncing_subscriptions=False
        self.vpn_conflict_path=client.PROFILES.parent/"vpn-switch.txt"
        self.vpn_conflict=self.vpn_conflict_path.read_text().strip() if self.vpn_conflict_path.exists() else "refuse"
        self.switch_pending=None
        self.theme_path = client.PROFILES.parent / "theme.txt"
        self.dark = not self.theme_path.exists() or self.theme_path.read_text().strip() != "light"
        root.title(f"Wayline {client.VERSION} · VPN")
        root.minsize(650, 480)
        root.geometry("920x720")
        icon_path = client.ENGINE.parent / "wayline.png"
        if icon_path.exists():
            self.icon = tk.PhotoImage(file=icon_path)
            root.iconphoto(True, self.icon)
        self.apply_theme()
        self.install_shortcuts()
        self.monitor_path=client.PROFILES.parent/"monitor.txt"
        self.monitor_enabled=not self.monitor_path.exists() or self.monitor_path.read_text().strip()!="off"
        root.protocol("WM_DELETE_WINDOW", self.close)

        outer = ttk.Frame(root, padding=12)
        outer.pack(fill="both", expand=True)
        sidebar = ttk.Frame(outer, padding=(0, 0, 12, 0))
        sidebar.pack(side="left", fill="y")
        ttk.Label(sidebar, text="Profiles").pack(anchor="w")
        self.picker = tk.Listbox(sidebar, width=21, exportselection=False)
        self.picker.pack(fill="y", expand=True, pady=(4, 8))
        self.picker.bind("<<ListboxSelect>>", self.select)
        for label, action in (("New", self.new), ("Rename", self.rename_profile), ("Duplicate", self.duplicate), ("Save", self.save), ("Import profile", self.import_profile),
                              ("Export profile", self.export_profile), ("Forget password", self.forget),
                              ("Traffic monitor",self.show_monitor),("Shortcuts",self.shortcut_settings),("VPN switching settings", self.vpn_switch_settings), ("Dark / light mode", self.toggle_theme), ("Switch / connect", self.switch_combination)):
            ttk.Button(sidebar, text=label, command=self.action(action)).pack(fill="x", pady=2)

        pane = ttk.Frame(outer)
        pane.pack(side="left", fill="both", expand=True)
        pane.columnconfigure(1, weight=1)
        tabs = ttk.Notebook(pane)
        self.tabs=tabs
        tabs.grid(row=0, columnspan=2, sticky="nsew")
        pane.rowconfigure(0, weight=1)
        settings = self.scroll_tab(tabs, "Connection")
        chains = self.scroll_tab(tabs, "Chain")
        xrays = self.scroll_tab(tabs, "Xrays")
        activity=self.scroll_tab(tabs,"Logs")
        xrays.columnconfigure(1,weight=1)
        activity.columnconfigure(0,weight=1)
        for tab in (settings, chains):
            tab.columnconfigure(1, weight=1)
        self.app_mode=tk.StringVar(value="all")
        self.app_summary=tk.StringVar()
        advanced=ttk.Frame(settings)
        advanced.columnconfigure(1,weight=1)
        self.advanced=advanced
        for row, (key, title) in enumerate((
            ("name", "Profile name"), ("gateway", "SSL-VPN gateway"), ("port", "Gateway port"),
            ("username", "Username"), ("password", "VPN password"), ("realm", "Realm"),
            ("certificateSha256", "IT-verified SHA-256"), ("listenPort", "Local proxy port"), ("dns", "VPN DNS override"),
        )):
            self.field(advanced if row>=5 else settings, row-5 if row>=5 else row, key, title, hidden=key == "password")
        ttk.Button(advanced,text="Manage trusted fingerprints",command=self.action(self.manage_certificates)).grid(row=5,columnspan=2,sticky="w",pady=8)
        ttk.Label(settings,text="Apps using the VPN").grid(row=14,column=0,sticky="w")
        ttk.Combobox(settings,textvariable=self.app_mode,values=("all","include","exclude"),state="readonly").grid(row=14,column=1,sticky="ew")
        ttk.Button(settings,text="Choose apps",command=self.action(self.choose_apps)).grid(row=15,column=0,sticky="w",pady=8)
        ttk.Label(settings,textvariable=self.app_summary).grid(row=15,column=1,sticky="w")
        ttk.Label(settings,text="VPN mode only. Enabled domain policies take priority over app rules.",wraplength=450).grid(row=16,columnspan=2,sticky="w")
        self.vpn_proxy=tk.BooleanVar(value=True);ttk.Checkbutton(settings,text="Enable local proxy while in VPN mode",variable=self.vpn_proxy).grid(row=17,columnspan=2,sticky="w")
        self.domain_policies={"domainPolicy":{},"afterDomainPolicy":{}};self.direct_dns=[]
        self.after_mode=tk.StringVar(value="all");self.after_apps=[];self.after_summary=tk.StringVar()
        ttk.Label(settings,text="Apps using all After hops").grid(row=18,column=0,sticky="w");ttk.Combobox(settings,textvariable=self.after_mode,values=("all","include","exclude"),state="readonly").grid(row=18,column=1,sticky="ew")
        def after_selected(paths):self.after_apps=paths;self.after_summary.set(f"{len(paths)} apps selected")
        ttk.Button(settings,text="Choose After-chain apps",command=self.action(lambda:self.choose_apps(self.after_apps,after_selected))).grid(row=19,column=0,sticky="w");ttk.Label(settings,textvariable=self.after_summary).grid(row=19,column=1,sticky="w")
        ttk.Button(settings,text="Connection domain rules…",command=self.action(lambda:self.edit_domains("connection"))).grid(row=20,columnspan=2,sticky="w",pady=(12,4))
        ttk.Button(settings,text="After-chain domain rules…",command=self.action(lambda:self.edit_domains("after"))).grid(row=21,columnspan=2,sticky="w",pady=4)
        self.advanced_visible=False
        ttk.Button(settings,text="Advanced options",command=self.toggle_advanced).grid(row=12,columnspan=2,sticky="w",pady=10)
        self.mode = tk.StringVar(value="proxy")
        ttk.Label(settings, text="Mode").grid(row=9, column=0, sticky="w", padx=(0, 8))
        ttk.Combobox(settings, textvariable=self.mode, values=("proxy", "vpn"), state="readonly").grid(row=9, column=1, sticky="ew")
        self.remember = tk.BooleanVar()
        ttk.Checkbutton(settings, text="Remember VPN password in desktop keyring", variable=self.remember).grid(row=10, columnspan=2, sticky="w", pady=6)
        self.main_vpn=tk.BooleanVar(value=True)
        ttk.Checkbutton(settings,text="Enable main VPN hop (Fortinet SSL-VPN)",variable=self.main_vpn).grid(row=8,columnspan=2,sticky="w")
        self.reconnect=tk.BooleanVar()
        ttk.Checkbutton(settings,text="Auto reconnect after connection loss",variable=self.reconnect).grid(row=11,columnspan=2,sticky="w")
        for row, (side, label) in enumerate((("before", "Before VPN"), ("after", "After VPN"))):
            group = ttk.LabelFrame(chains, text=label, padding=6)
            group.grid(row=row*2, columnspan=3, sticky="ew", pady=5)
            self.hop_boxes[side] = group
        ttk.Checkbutton(chains,text="Main VPN hop · Fortinet SSL-VPN",variable=self.main_vpn).grid(row=1,columnspan=3,sticky="w",pady=8)
        self.subscription_tabs=ttk.Notebook(xrays,height=1);self.subscription_tabs.grid(row=0,columnspan=3,sticky="ew");self.subscription_tabs.bind("<<NotebookTabChanged>>",self.select_subscription_tab)
        self.xray_box=ttk.LabelFrame(xrays,text="Saved Xray configurations",padding=6)
        self.xray_box.grid(row=1,columnspan=3,sticky="ew",pady=6)
        for row, (key, label) in enumerate((
            ("xrayName","Configuration name"),("xrayConfig", "Xray JSON path"), ("xrayExecutable", "Xray executable path"), ("xrayOutboundTag", "Xray outbound tag"),
        ), start=2):
            self.field(xrays, row, key, label)
        for row, key in ((3, "xrayConfig"), (4, "xrayExecutable")):
            ttk.Button(xrays, text="Browse…", command=lambda key=key: self.browse(key)).grid(row=row, column=2, padx=(6, 0))
        ttk.Button(xrays,text="Edit configuration settings",command=self.action(self.edit_xray_settings)).grid(row=6,columnspan=3,sticky="ew",pady=6)
        import_bar = ttk.Frame(xrays)
        import_bar.grid(row=7, columnspan=3, sticky="ew", pady=8)
        ttk.Button(import_bar,text="Import file",command=self.action(self.import_xray_file)).pack(side="left",padx=4)
        ttk.Button(import_bar, text="Paste Xray", command=self.action(self.paste_xray)).pack(side="left")
        ttk.Button(import_bar, text="Xray share link…", command=self.action(self.enter_xray)).pack(side="left", padx=6)
        subscription_bar=ttk.Frame(xrays);subscription_bar.grid(row=8,columnspan=3,sticky="ew")
        ttk.Button(subscription_bar,text="Subscription…",command=self.action(self.subscription_prompt)).pack(side="left")
        ttk.Button(subscription_bar,text="Refresh subscriptions",command=self.action(self.refresh_subscriptions)).pack(side="left",padx=6)
        ttk.Button(subscription_bar,text="Manage subscriptions",command=self.action(self.manage_subscriptions)).pack(side="left")
        self.direct_download=tk.BooleanVar(value=False);ttk.Checkbutton(xrays,text="Download directly (skip Wayline connection)",variable=self.direct_download).grid(row=9,columnspan=3,sticky="w")
        ttk.Label(chains, text="Tick the hops to use. Enter a username in a proxy URL to request a password at Connect.",
                  wraplength=450, justify="left").grid(row=8, columnspan=3, sticky="w", pady=10)

        bar = ttk.Frame(pane)
        bar.grid(row=1, columnspan=2, sticky="ew", pady=8)
        self.connect_button = ttk.Button(bar, text="Connect", command=self.action(self.connect))
        self.connect_button.pack(side="left")
        self.stop_button = ttk.Button(bar, text="Disconnect", command=self.stop, state="disabled")
        self.stop_button.pack(side="left", padx=6)
        ttk.Button(bar, text="Copy gateway fingerprint", command=self.copy_certificate).pack(side="right")
        ttk.Button(bar,text="Active connections",command=self.show_sessions).pack(side="left",padx=6)
        self.status = tk.StringVar(value="Disconnected")
        ttk.Label(pane, textvariable=self.status).grid(row=2, columnspan=2, sticky="w")
        self.log = tk.Text(activity, height=22, width=55, state="disabled", wrap="word")
        self.log.grid(row=1,column=0,sticky="nsew",pady=(8,0))
        activity.rowconfigure(1,weight=1)
        log_actions=ttk.Frame(activity)
        log_actions.grid(row=0,column=0,sticky="ew")
        ttk.Button(log_actions,text="Copy logs",command=self.copy_logs).pack(side="left")
        ttk.Button(log_actions,text="Clear logs",command=self.clear_logs).pack(side="left",padx=6)
        self.populate(next(iter(self.profiles), None))
        self.root.after(100, self.poll)
        def live_app_selection(event):
            if self.child and str(event.widget.cget("textvariable")) in (str(self.app_mode),str(self.after_mode)):self.action(self.persist_routing)()
        self.root.bind("<<ComboboxSelected>>",live_app_selection,add="+")

    def choose_apps(self, paths=None, callback=None):
        dialog=tk.Toplevel(self.root);dialog.title("Choose applications");dialog.geometry("720x600");dialog.minsize(520,420);dialog.transient(self.root)
        panel=ttk.Frame(dialog,padding=18);panel.pack(fill="both",expand=True);panel.columnconfigure(0,weight=1);panel.rowconfigure(4,weight=1)
        ttk.Label(panel,text="Choose applications",font=("TkDefaultFont",17,"bold")).grid(row=0,column=0,sticky="w")
        ttk.Label(panel,text="Search running apps or browse for an executable.").grid(row=1,column=0,sticky="w",pady=(4,12))
        inventory=set(self.app_paths if paths is None else paths)
        for path in Path("/proc").glob("[0-9]*/exe"):
            try:inventory.add(str(path.resolve(strict=True)))
            except OSError:pass
        selected=set(self.app_paths if paths is None else paths);query=tk.StringVar();selected_only=tk.BooleanVar(value=False)
        search=ttk.Entry(panel,textvariable=query);search.grid(row=2,column=0,sticky="ew",pady=(0,8))
        filters=ttk.Frame(panel);filters.grid(row=3,column=0,sticky="ew",pady=(0,8));count=tk.StringVar();ttk.Label(filters,textvariable=count).pack(side="left")
        viewport=ttk.Frame(panel);viewport.grid(row=4,column=0,sticky="nsew");viewport.rowconfigure(0,weight=1);viewport.columnconfigure(0,weight=1)
        canvas=tk.Canvas(viewport,highlightthickness=0,background=dialog.cget("background"));canvas.grid(row=0,column=0,sticky="nsew")
        rows=ttk.Frame(canvas);window=canvas.create_window((0,0),window=rows,anchor="nw");canvas.bind("<Configure>",lambda e:canvas.itemconfigure(window,width=e.width));rows.bind("<Configure>",lambda e:canvas.configure(scrollregion=canvas.bbox("all")))
        scroll=ttk.Scrollbar(viewport,command=canvas.yview);scroll.grid(row=0,column=1,sticky="ns");canvas.configure(yscrollcommand=scroll.set)
        def render(*_):
            for widget in rows.winfo_children():widget.destroy()
            visible=[path for path in sorted(inventory,key=lambda v:Path(v).name.lower()) if query.get().lower() in path.lower() and (not selected_only.get() or path in selected)]
            for path in visible:
                card=ttk.Frame(rows,padding=12,relief="solid",borderwidth=1);card.pack(fill="x",pady=(0,8));card.columnconfigure(1,weight=1)
                checked=tk.BooleanVar(value=path in selected)
                def change(path=path,checked=checked):
                    if checked.get():selected.add(path)
                    else:selected.discard(path)
                    if selected_only.get():render()
                    else:count.set(f"{len(selected)} selected · {len(visible)} shown")
                ttk.Checkbutton(card,variable=checked,command=change).grid(row=0,column=0,rowspan=2,padx=(0,12))
                ttk.Label(card,text=Path(path).name,font=("TkDefaultFont",11,"bold")).grid(row=0,column=1,sticky="w")
                ttk.Label(card,text=path,wraplength=max(320,dialog.winfo_width()-140)).grid(row=1,column=1,sticky="w",pady=(3,0))
            if not visible:ttk.Label(rows,text="No applications match this filter.",padding=14).pack(anchor="w")
            count.set(f"{len(selected)} selected · {len(visible)} shown")
        query.trace_add("write",render);ttk.Checkbutton(filters,text="Selected only",variable=selected_only,command=render).pack(side="right")
        def browse():
            for value in filedialog.askopenfilenames(parent=dialog,title="Choose executables"):
                path=str(Path(value).resolve());inventory.add(path);selected.add(path)
            render()
        def apply():
            if callback:callback(sorted(selected))
            else:self.app_paths=sorted(selected);self.app_summary.set(f"{len(selected)} apps selected")
            dialog.destroy()
            if self.child:self.persist_routing()
        def clear():selected.clear();render()
        bar=ttk.Frame(panel);bar.grid(row=5,column=0,sticky="ew",pady=(14,0));bar.columnconfigure((0,1),weight=1)
        for row,column,text,command in [(0,0,"Browse applications…",browse),(0,1,"Clear selection",clear),(1,0,"Cancel",dialog.destroy),(1,1,"Apply selection",apply)]:
            ttk.Button(bar,text=text,command=command).grid(row=row,column=column,sticky="ew",padx=4,pady=4,ipady=6)
        render();search.focus_set()

    def toggle_advanced(self):
        self.advanced_visible=not self.advanced_visible
        if self.advanced_visible:self.advanced.grid(row=13,columnspan=2,sticky="ew")
        else:self.advanced.grid_remove()

    def rename_profile(self):
        if self.child:return
        value=simpledialog.askstring("Rename VPN profile","Profile name",initialvalue=self.fields["name"].get(),parent=self.root)
        if value and value.strip():
            self.fields["name"].set(value.strip())
            self.save()

    def clear_logs(self):
        self.log.configure(state="normal");self.log.delete("1.0",tk.END);self.log.configure(state="disabled")

    def copy_logs(self):
        self.root.clipboard_clear();self.root.clipboard_append(self.log.get("1.0",tk.END))

    def open_xray(self,entry):
        self.select_xray(entry)
        self.edit_xray_settings()

    def edit_xray_settings(self):
        if self.child:raise ValueError("Disconnect before editing a saved configuration.")
        self.commit_xray()
        entry=self.selected_xray
        if entry is None:raise ValueError("Select a saved Xray configuration first.")
        config=json.loads(Path(entry["configFile"]).read_text(encoding="utf-8-sig"))
        out=next((o for o in config["outbounds"] if o.get("tag")==entry["outboundTag"]),None) if entry.get("outboundTag") else next((o for o in config["outbounds"] if o.get("protocol") not in {"freedom","blackhole"}),None)
        if out is None:raise ValueError("Select a matching outbound tag.")
        settings=out["settings"];server=(settings.get("vnext") or settings.get("servers"))[0];account=(server.get("users") or [server])[0]
        dialog=tk.Toplevel(self.root);dialog.title("Xray settings · "+entry["name"]);dialog.geometry("640x620");dialog.transient(self.root)
        tabs=ttk.Notebook(dialog);tabs.pack(fill="both",expand=True,padx=16,pady=12)
        form=ttk.Frame(tabs,padding=12);raw=ttk.Frame(tabs);tabs.add(form,text="Connection");tabs.add(raw,text="JSON settings");form.columnconfigure(1,weight=1)
        fields={}
        for row,(key,label,value) in enumerate([("name","Configuration name",entry["name"]),("address","Server",server["address"]),("port","Port",str(server["port"])),("credential","User ID / password",account.get("id",account.get("password",""))),("tag","Outbound tag",out.get("tag",""))]):
            ttk.Label(form,text=label).grid(row=row,column=0,sticky="w",pady=8,padx=(0,12));fields[key]=tk.StringVar(value=value);ttk.Entry(form,textvariable=fields[key],show="*" if key=="credential" else "").grid(row=row,column=1,sticky="ew")
        ttk.Label(form,text="Use JSON settings for transport, TLS, Reality and all other options.",wraplength=500).grid(row=6,columnspan=2,sticky="w",pady=20)
        text=tk.Text(raw,wrap="none",font=("Consolas",11));text.pack(fill="both",expand=True);text.insert("1.0",json.dumps(config,indent=2))
        def save():
            updated=json.loads(text.get("1.0",tk.END)) if tabs.index(tabs.select())==1 else config
            if tabs.index(tabs.select())==0:
                number=int(fields["port"].get())
                if not fields["address"].get().strip() or not 1<=number<=65535:raise ValueError("Enter a server and valid port.")
                server.update(address=fields["address"].get().strip(),port=number)
                key="id" if "id" in account else "password"
                if key in account or fields["credential"].get():account[key]=fields["credential"].get()
                out["tag"]=fields["tag"].get().strip()
            if not isinstance(updated.get("outbounds"),list) or not updated["outbounds"]:raise ValueError("Configuration needs outbounds.")
            name=fields["name"].get().strip()
            if not name:raise ValueError("Enter a name.")
            updated["remarks"]=name
            path=self.client.import_xray(json.dumps(updated))
            entry.update(name=name,configFile=path,outboundTag=fields["tag"].get().strip())
            self.selected_xray=None;self.select_xray(entry);self.save();self.render_xrays();self.render_hops("before");self.render_hops("after");self.persist_routing();dialog.destroy()
        ttk.Button(dialog,text="Save configuration",command=self.action(save)).pack(fill="x",padx=16,pady=(0,16))

    def manage_certificates(self):
        trusted=self.profiles.get(self.selected,{}).get("trustedCertificates",[])
        dialog=tk.Toplevel(self.root);dialog.title("Trusted fingerprints");dialog.transient(self.root)
        box=tk.Listbox(dialog,width=70,height=8);box.pack(fill="both",expand=True,padx=16,pady=16)
        for value in trusted:box.insert(tk.END,value)
        def remove():
            if box.curselection():
                index=box.curselection()[0];trusted.pop(index);box.delete(index);self.client.save(self.profiles)
        ttk.Button(dialog,text="Remove selected",command=remove).pack(pady=(0,16))

    def certificate_decision(self,fingerprint):
        dialog=tk.Toplevel(self.root);dialog.title("Gateway certificate");dialog.transient(self.root);dialog.grab_set()
        panel=ttk.Frame(dialog,padding=22);panel.pack(fill="both",expand=True)
        ttk.Label(panel,text="The gateway certificate could not be verified. Proceed only if you recognize or independently verified this SHA-256 fingerprint.",wraplength=490).pack(anchor="w")
        value=ttk.Entry(panel,width=68);value.insert(0,fingerprint);value.configure(state="readonly");value.pack(fill="x",pady=16)
        remember=tk.BooleanVar();ttk.Checkbutton(panel,text="Remember for this VPN profile",variable=remember).pack(anchor="w")
        def proceed():
            if remember.get():
                profile=self.profiles[self.selected];trusted=profile.setdefault("trustedCertificates",[])
                if fingerprint not in trusted:
                    if len(trusted)>=31:raise ValueError("Remove an old fingerprint first.")
                    trusted.append(fingerprint)
                self.client.save(self.profiles)
            else:self.once_fingerprint=fingerprint
            self.retry_certificate=True
            if self.child is None:self.retry_certificate=False;self.queue_connect()
            dialog.destroy()
        actions=ttk.Frame(panel);actions.pack(fill="x",pady=(18,0));ttk.Button(actions,text="Cancel",command=dialog.destroy).pack(side="left");ttk.Button(actions,text="Proceed",command=self.action(proceed)).pack(side="right")

    def scroll_tab(self, tabs, title):
        container = ttk.Frame(tabs)
        tabs.add(container, text=title)
        canvas = tk.Canvas(container, highlightthickness=0, bg=self.palette["bg"])
        scrollbar = ttk.Scrollbar(container, orient="vertical", command=canvas.yview)
        canvas.configure(yscrollcommand=scrollbar.set)
        scrollbar.pack(side="right", fill="y")
        canvas.pack(side="left", fill="both", expand=True)
        inner = ttk.Frame(canvas, padding=10)
        window = canvas.create_window((0, 0), window=inner, anchor="nw")
        inner.bind("<Configure>", lambda _event: canvas.configure(scrollregion=canvas.bbox("all")))
        canvas.bind("<Configure>", lambda event: canvas.itemconfigure(window, width=event.width))
        canvas.bind("<MouseWheel>", lambda event: canvas.yview_scroll(-int(event.delta / 120), "units"))
        canvas.bind("<Button-4>", lambda _event: canvas.yview_scroll(-1, "units"))
        canvas.bind("<Button-5>", lambda _event: canvas.yview_scroll(1, "units"))
        return inner

    def apply_theme(self):
        self.palette = ({"bg": "#101823", "panel": "#1b2838", "fg": "#e4edf7", "accent": "#53d9c3"}
                        if self.dark else {"bg": "#f1f5f8", "panel": "#ffffff", "fg": "#1c293e", "accent": "#116d66"})
        p = self.palette
        style = ttk.Style(self.root)
        style.theme_use("clam")
        style.configure(".", background=p["bg"], foreground=p["fg"], fieldbackground=p["panel"])
        style.configure("TButton", background=p["panel"], padding=(9, 5))
        style.map("TButton", background=[("active", p["accent"])], foreground=[("active", "#101823")])
        style.configure("TNotebook.Tab", background=p["panel"], padding=(10, 6))
        style.map("TNotebook.Tab", background=[("selected", p["accent"])], foreground=[("selected", "#101823")])
        style.configure("TEntry", fieldbackground=p["panel"], insertcolor=p["fg"])
        self.root.option_add("*Background", p["bg"])
        self.root.option_add("*Foreground", p["fg"])
        self.root.option_add("*selectBackground", p["accent"])
        self.root.option_add("*selectForeground", "#101823")
        self.root.option_add("*insertBackground", p["fg"])
        self.root.configure(bg=p["bg"])
        def color(widget):
            if isinstance(widget, (tk.Text, tk.Listbox)):
                widget.configure(bg=p["panel"], fg=p["fg"], selectbackground=p["accent"],
                                 selectforeground="#101823", highlightbackground=p["bg"])
            elif isinstance(widget, tk.Canvas):
                widget.configure(bg=p["bg"])
            for child in widget.winfo_children():
                color(child)
        color(self.root)

    def toggle_theme(self):
        self.dark = not self.dark
        self.theme_path.parent.mkdir(parents=True, exist_ok=True)
        self.theme_path.write_text("dark" if self.dark else "light")
        self.apply_theme()

    def render_hops(self, side):
        group = self.hop_boxes[side]
        for widget in group.winfo_children():
            widget.destroy()
        for index, hop in enumerate(self.hop_data[side]):
            row = ttk.Frame(group)
            row.pack(fill="x")
            enabled = tk.BooleanVar(value=hop.get("enabled", True))
            def toggle(hop=hop, enabled=enabled):
                hop["enabled"] = enabled.get()
                self.render_xrays();self.persist_routing()
            ttk.Checkbutton(row, variable=enabled, command=toggle).pack(side="left")
            saved=next((entry for entry in self.xray_data if entry["id"]==hop.get("xrayId")),None)
            label = "Xray · "+saved["name"] if saved else self.client.format_hop(hop).removeprefix("!")
            ttk.Button(row, text=label, command=self.action(lambda side=side, index=index: self.edit_hop(side, index))).pack(side="left", fill="x", expand=True)
            if side=="after":
                ttk.Button(row,text="Apps",command=self.action(lambda index=index:self.edit_hop_apps(index))).pack(side="left")
                ttk.Button(row,text="Domains",command=self.action(lambda index=index:self.edit_domains("hop",index))).pack(side="left")
            ttk.Button(row, text="↑", width=2, command=lambda side=side, index=index: self.move_hop(side, index)).pack(side="left")
            ttk.Button(row, text="×", width=2, command=lambda side=side, index=index: self.remove_hop(side, index)).pack(side="left")
        ttk.Button(group, text="Add hop", command=self.action(lambda: self.edit_hop(side))).pack(anchor="w", pady=4)
        if self.child:self.lock_children(group,False)

    def edit_domains(self,scope,index=None):

        key="domainPolicy" if scope=="connection" else "afterDomainPolicy"
        source=self.hop_data["after"][index].get("domainPolicy",{}) if scope=="hop" else self.domain_policies[key]
        draft=self.client.domain_policy(source);entries=draft["rules"]
        dialog=tk.Toplevel(self.root);dialog.title("Connection domain rules" if scope=="connection" else "After-chain domain rules" if scope=="after" else "After-hop domain rules");dialog.geometry("720x650");dialog.minsize(520,440);dialog.transient(self.root)
        panel=ttk.Frame(dialog,padding=20);panel.pack(fill="both",expand=True);panel.columnconfigure(0,weight=1);panel.rowconfigure(5,weight=1)
        ttk.Label(panel,text=dialog.title(),font=("TkDefaultFont",18,"bold")).grid(row=0,column=0,sticky="w")
        help_text="Bypass sends listed sites directly, including DNS. Use only sends other named sites directly. Domains override app rules." if scope=="connection" else "Bypass skips these After hops for listed sites. Use only applies them just to listed sites. Remaining hops and the main VPN stay in place."
        ttk.Label(panel,text=help_text,wraplength=620).grid(row=1,column=0,sticky="w",pady=(8,14))
        labels={"all":"Off (keep rules)","exclude":"Bypass listed sites","include":"Use only for listed sites"};mode=tk.StringVar(value=labels[draft["mode"]]);ttk.Combobox(panel,textvariable=mode,values=list(labels.values()),state="readonly").grid(row=2,column=0,sticky="ew")
        dns=tk.StringVar(value=" ".join(self.direct_dns))
        if scope=="connection":
            ttk.Label(panel,text="Direct DNS: optional IPv4 / IPv6 addresses. Empty uses 1.1.1.1.").grid(row=3,column=0,sticky="w",pady=(12,4));ttk.Entry(panel,textvariable=dns).grid(row=4,column=0,sticky="ew")
        viewport=ttk.Frame(panel);viewport.grid(row=5,column=0,sticky="nsew",pady=12);viewport.columnconfigure(0,weight=1);viewport.rowconfigure(0,weight=1)
        canvas=tk.Canvas(viewport,highlightthickness=0,background=dialog.cget("background"));canvas.grid(row=0,column=0,sticky="nsew");scroll=ttk.Scrollbar(viewport,command=canvas.yview);scroll.grid(row=0,column=1,sticky="ns");canvas.configure(yscrollcommand=scroll.set);rows=ttk.Frame(canvas);window=canvas.create_window((0,0),window=rows,anchor="nw");canvas.bind("<Configure>",lambda event:canvas.itemconfigure(window,width=event.width));rows.bind("<Configure>",lambda event:canvas.configure(scrollregion=canvas.bbox("all")))
        def edit(original=None):
            form=tk.Toplevel(dialog);form.title("Add domain / IP" if original is None else "Edit domain");form.geometry("540x360");form.transient(dialog);box=ttk.Frame(form,padding=20);box.pack(fill="both",expand=True)
            name=tk.StringVar(value=(original or {}).get("domain",""));sub=tk.BooleanVar(value=(original or {}).get("subdomains",False));enabled=tk.BooleanVar(value=(original or {}).get("enabled",True))
            regex=tk.BooleanVar(value=(original or {}).get("regex",False))
            ttk.Label(box,text="Domain / IP / CIDR / regex").pack(anchor="w");field=ttk.Entry(box,textvariable=name);field.pack(fill="x",pady=8);ttk.Checkbutton(box,text="Include subdomains",variable=sub).pack(anchor="w");ttk.Checkbutton(box,text="Regular expression (whole hostname, ignores case)",variable=regex).pack(anchor="w");ttk.Label(box,text="RE2 syntax; use xn-- names. Subdomains option applies to literal domains.",wraplength=460).pack(anchor="w",pady=8);ttk.Checkbutton(box,text="Enabled",variable=enabled).pack(anchor="w")
            def apply_entry():
                value=self.client.domain_policy(dict(mode="exclude",rules=[dict(domain=name.get(),subdomains=sub.get(),enabled=enabled.get(),regex=regex.get())]))["rules"][0]
                if original is None:
                    if len(entries)>=512:raise ValueError("At most 512 domain rules are supported.")
                    entries.append(value)
                else:original.clear();original.update(value)
                render();form.destroy()
            actions=ttk.Frame(box);actions.pack(fill="x",pady=14);ttk.Button(actions,text="Cancel",command=form.destroy).pack(side="left");ttk.Button(actions,text="Save domain",command=self.action(apply_entry)).pack(side="right");field.focus_set()
        def render():
            for child in rows.winfo_children():child.destroy()
            for item in entries:
                card=ttk.Frame(rows,padding=12,relief="solid",borderwidth=1);card.pack(fill="x",pady=(0,8));enabled=tk.BooleanVar(value=item["enabled"])
                ttk.Checkbutton(card,text=item["domain"],variable=enabled,command=lambda item=item,enabled=enabled:item.update(enabled=enabled.get())).pack(anchor="w")
                ttk.Label(card,text="Regular expression · whole hostname · ignore case" if item.get("regex") else "Exact domain and all subdomains" if item["subdomains"] else "Exact domain or IP / CIDR").pack(anchor="w",pady=5);bar=ttk.Frame(card);bar.pack(fill="x")
                ttk.Button(bar,text="Edit",command=lambda item=item:edit(item)).pack(side="left")
                def remove(item=item):entries.remove(item);render()
                ttk.Button(bar,text="Remove",command=remove).pack(side="left",padx=6)
            if not entries:ttk.Label(rows,text="No domains yet. Add an entry below.",padding=14).pack(anchor="w")
        def apply():
            draft["mode"]=next(k for k,v in labels.items() if v==mode.get());value=self.client.domain_policy(draft)
            if scope=="hop":self.hop_data["after"][index]["domainPolicy"]=value
            else:self.domain_policies[key]=value
            if scope=="connection":
                addresses=dns.get().replace(","," ").split()
                for address in addresses:__import__("ipaddress").ip_address(address)
                if len(addresses)>8:raise ValueError("Use at most eight direct DNS servers.")
                self.direct_dns=addresses
            self.persist_routing();dialog.destroy()
        footer=ttk.Frame(panel);footer.grid(row=6,column=0,sticky="ew");footer.columnconfigure((0,1),weight=1);ttk.Button(footer,text="Add domain / IP",command=edit).grid(row=0,columnspan=2,sticky="ew",pady=(0,8));ttk.Button(footer,text="Cancel",command=dialog.destroy).grid(row=1,column=0,sticky="ew",padx=4);ttk.Button(footer,text="Apply rules",command=self.action(apply)).grid(row=1,column=1,sticky="ew",padx=4);render()

    def edit_hop_apps(self,index):
        hop=self.hop_data["after"][index];dialog=tk.Toplevel(self.root);dialog.title("Apps using this hop");dialog.geometry("520x270");dialog.transient(self.root)
        labels={"all":"All apps","include":"Only selected apps","exclude":"All except selected apps"};policy=tk.StringVar(value=labels.get(hop.get("appFilterMode","all"),"All apps"));apps=list(hop.get("appFilterApps",[]));summary=tk.StringVar(value=f"{len(apps)} apps selected")
        ttk.Label(dialog,text="Apps skipping this hop still use the VPN and other matching After hops.",wraplength=470).pack(padx=20,pady=16)
        ttk.Combobox(dialog,textvariable=policy,values=list(labels.values()),state="readonly").pack(fill="x",padx=20)
        ttk.Label(dialog,textvariable=summary).pack(pady=8)
        def update(selected):apps[:]=selected;summary.set(f"{len(apps)} apps selected")
        ttk.Button(dialog,text="Choose apps",command=lambda:self.choose_apps(apps,update)).pack()
        def save():hop["appFilterMode"]=next(k for k,v in labels.items() if v==policy.get());hop["appFilterApps"]=list(apps);self.render_hops("after");self.persist_routing();dialog.destroy()
        ttk.Button(dialog,text="Save",command=save).pack(pady=12)

    def edit_hop(self, side, index=None):
        if index is not None and self.hop_data[side][index].get("type")=="xray":
            entry=next((entry for entry in self.xray_data if entry["id"]==self.hop_data[side][index]["xrayId"]),None)
            if entry:self.select_xray(entry)
            return
        existing = "" if index is None else self.client.format_hop(self.hop_data[side][index])
        value = simpledialog.askstring("Proxy hop", "Proxy URL, for example socks5://127.0.0.1:10808",
                                       initialvalue=existing, parent=self.root)
        if value:
            hop = self.client.parse_hop(value.strip())
            if index is None:
                self.hop_data[side].append(hop)
            else:
                hop.update({k:v for k,v in self.hop_data[side][index].items() if k in ("appFilterMode","appFilterApps","domainPolicy")})
                self.hop_data[side][index] = hop
            self.render_hops(side);self.persist_routing()

    def move_hop(self, side, index):
        if index > 0:
            chain = self.hop_data[side]
            chain[index - 1], chain[index] = chain[index], chain[index - 1]
            self.render_hops(side);self.persist_routing()

    def remove_hop(self, side, index):
        self.hop_data[side].pop(index)
        self.render_hops(side)
        self.render_xrays();self.persist_routing()

    def paste_xray(self):
        self.add_xray(self.root.clipboard_get())

    def enter_xray(self):
        text = simpledialog.askstring("Xray share link", "Paste a vmess://, vless://, trojan:// or ss:// link.", parent=self.root)
        if text:
            self.add_xray(text)

    def import_xray_file(self):
        path=filedialog.askopenfilename(parent=self.root,filetypes=[("Xray JSON","*.json"),("All files","*")])
        if path:
            with Path(path).open("r",encoding="utf-8-sig") as source:text=source.read(self.client.SIZES["profile"]+1)
            self.add_xray(text)

    def add_xray(self,text):
        if text.strip().startswith("https://") or "\n" in text and not text.lstrip().startswith("{"):return self.add_subscription(text)
        self.commit_xray()
        path=self.client.import_xray(text)
        entry={"id":uuid4().hex,"name":json.loads(Path(path).read_text()).get("remarks") or f"Xray {len(self.xray_data)+1}","configFile":path,"executable":self.fields["xrayExecutable"].get(),"outboundTag":""}
        self.xray_data.append(entry)
        if not self.child:self.hop_data["after"].append({"type":"xray","xrayId":entry["id"],"enabled":True})
        self.select_xray(entry)
        self.render_xrays()
        self.render_hops("after")
        if self.child:
            self.profiles[self.selected]["xrays"]=[item.copy() for item in self.xray_data]
            self.client.save(self.profiles)
            self.set_runtime_lock(True)

    def subscription_prompt(self):
        value=simpledialog.askstring("Subscription","HTTPS subscription URL",parent=self.root)
        if value:self.add_subscription(value)

    def add_subscription(self,text):
        if self.library_busy:raise ValueError("Wait for the current import to finish.")
        name,profile=self.values()
        self.library_busy=True
        proxy=f"socks5://127.0.0.1:{self.session_info.get(self.selected,{}).get('port',1080)}" if self.child and not self.direct_download.get() else ""
        # Download and parse away from Tk's event loop; apply results in poll().
        def work():
            try:
                added=skipped=0
                for value in (text if isinstance(text,list) else [text]):
                    a,s=self.client.import_library(profile,value,proxy);added+=a;skipped+=s
                self.events.put({"library":(name,profile,added,skipped)})
            except Exception as error:self.events.put({"library_error":str(error)})
        Thread(target=work,daemon=True).start()

    def manage_subscriptions(self):
        target=self.selected;profile=self.profiles[target];dialog=tk.Toplevel(self.root);dialog.title("Subscriptions");dialog.geometry("780x490");panel=ttk.Frame(dialog,padding=20);panel.pack(fill="both",expand=True)
        ttk.Label(panel,text="Subscriptions · "+target,font=("TkDefaultFont",20,"bold")).pack(anchor="w");ttk.Label(panel,text="Update uses the download route on the Xrays page. Private URLs are visible only in Edit.",wraplength=700).pack(anchor="w",pady=12)
        table=ttk.Treeview(panel,columns=("name","host","updated"),show="headings",selectmode="browse");table.pack(fill="both",expand=True)
        for key,label in (("name","Name"),("host","Source host"),("updated","Last update")):table.heading(key,text=label);table.column(key,width=200)
        def render():
            for item in table.get_children():table.delete(item)
            for sub in profile.get("subscriptions",[]):table.insert("","end",iid=sub["id"],values=(sub.get("name","Subscription"),__import__("urllib.parse",fromlist=["urlsplit"]).urlsplit(sub["url"]).hostname,sub.get("updatedAt","Never")))
        def selected():
            if self.library_busy:raise ValueError("Wait for the current import.")
            if not table.selection():raise ValueError("Select a subscription.")
            return next(s for s in profile["subscriptions"] if s["id"]==table.selection()[0])
        def edit():
            sub=selected();form=tk.Toplevel(dialog);form.title("Edit subscription");box=ttk.Frame(form,padding=20);box.pack(fill="both",expand=True);label=tk.StringVar(value=sub.get("name","Subscription"));url=tk.StringVar(value=sub["url"])
            for title,value in (("Name",label),("Private HTTPS URL",url)):ttk.Label(box,text=title).pack(anchor="w");ttk.Entry(box,textvariable=value,width=65).pack(fill="x",pady=8)
            def apply():self.client.edit_subscription(sub,label.get(),url.get());self.client.save(self.profiles);self.render_xrays();render();form.destroy()
            ttk.Button(box,text="Save",command=self.action(apply)).pack(anchor="e")
        def update():
            sub=selected()
            if self.selected!=target:raise ValueError("Select the source profile first.")
            self.add_subscription(sub["url"])
            def wait():
                if not dialog.winfo_exists():return
                if self.library_busy:dialog.after(250,wait);return
                latest=dict(self.profiles[target]);profile.clear();profile.update(latest);self.profiles[target]=profile;render()
            dialog.after(250,wait)
        def delete():
            sub=selected();choice=messagebox.askyesnocancel("Delete subscription","Yes: keep nodes under Manual. No: delete nodes and their chain references.",parent=dialog)
            if choice is None:return
            self.client.remove_subscription(profile,sub["id"],not choice);self.client.save(self.profiles)
            if self.selected==target:
                self.xray_data=[n.copy() for n in profile.get("xrays",[])];self.hop_data={side:[h.copy() for h in profile.get(side,[])] for side in ("before","after")};self.selected_subscription="*";self.render_xrays()
                for side in ("before","after"):self.render_hops(side)
                if not choice and self.child:self.persist_routing()
            render()
        actions=ttk.Frame(panel);actions.pack(fill="x",pady=14)
        for title,callback in (("Edit name / URL",edit),("Update selected",update),("Delete",delete),("Done",dialog.destroy)):ttk.Button(actions,text=title,command=self.action(callback)).pack(side="left",padx=4)
        render()

    def refresh_subscriptions(self):
        profile=self.profiles.get(self.selected,{})
        urls=[s["url"] for s in profile.get("subscriptions",[]) if self.selected_subscription=="*" or s["id"]==self.selected_subscription]
        if not urls:raise ValueError("Add a subscription first.")
        # Each refresh is explicit; retaining old nodes keeps existing references valid.
        self.add_subscription(urls)

    def duplicate(self):
        self.save()
        name=simpledialog.askstring("Duplicate combination","New profile name",initialvalue=str(self.selected)+" copy",parent=self.root)
        if name:self.client.duplicate_profile(self.profiles,self.selected,name);self.populate(name)

    def commit_xray(self):
        if self.selected_xray is not None:
            self.selected_xray.update(name=self.fields["xrayName"].get().strip() or "Xray",
                configFile=self.fields["xrayConfig"].get().strip(),executable=self.fields["xrayExecutable"].get().strip(),
                outboundTag=self.fields["xrayOutboundTag"].get().strip())

    def select_xray(self,entry):
        self.commit_xray()
        self.selected_xray=entry
        for field,key in [("xrayName","name"),("xrayConfig","configFile"),("xrayExecutable","executable"),("xrayOutboundTag","outboundTag")]:
            self.fields[field].set(entry.get(key,""))

    def select_subscription_tab(self,_event=None):
        if self.syncing_subscriptions:return
        selected=self.subscription_tabs.select()
        if selected:self.selected_subscription=self.subscription_groups[self.subscription_tabs.index(selected)][0];self.xray_page=0;self.render_xrays()

    def render_xrays(self):
        groups=[("*","All"),("","Manual")]+[(s["id"],s.get("name") if s.get("name") and s.get("name")!="Subscription" else f"Subscription {i+1}") for i,s in enumerate(self.profiles.get(self.selected,{}).get("subscriptions",[]))]
        if not any(group[0]==self.selected_subscription for group in groups):self.selected_subscription="*"
        if getattr(self,"subscription_groups",None)!=groups:
            self.syncing_subscriptions=True
            for tab in self.subscription_tabs.tabs():self.subscription_tabs.forget(tab)
            self.subscription_groups=groups
            for identity,label in groups:self.subscription_tabs.add(ttk.Frame(self.subscription_tabs),text=label)
            self.subscription_tabs.select(next((i for i,g in enumerate(groups) if g[0]==self.selected_subscription),0));self.syncing_subscriptions=False
        for widget in self.xray_box.winfo_children():widget.destroy()
        filtered=[n for n in self.xray_data if self.selected_subscription=="*" or n.get("subscriptionId","")==self.selected_subscription]
        self.xray_page=max(0,min(getattr(self,"xray_page",0),max(0,(len(filtered)-1)//32)))
        paging=ttk.Frame(self.xray_box);paging.pack(fill="x")
        def page(delta):self.xray_page=max(0,min(self.xray_page+delta,max(0,(len(filtered)-1)//32)));self.render_xrays()
        ttk.Button(paging,text="‹ Previous",command=lambda:page(-1)).pack(side="left");ttk.Label(paging,text=f"Page {self.xray_page+1} / {max(1,(len(filtered)+31)//32)} · {len(filtered)} nodes").pack(side="left",padx=8);ttk.Button(paging,text="Next ›",command=lambda:page(1)).pack(side="left")
        for entry in filtered[self.xray_page*32:(self.xray_page+1)*32]:
            row=ttk.Frame(self.xray_box)
            row.pack(fill="x")
            enabled=tk.BooleanVar(value=any(h.get("xrayId")==entry["id"] and h.get("enabled",True) for side in ("before","after") for h in self.hop_data[side]))
            def toggle(entry=entry,enabled=enabled):
                references=[h for side in ("before","after") for h in self.hop_data[side] if h.get("xrayId")==entry["id"]]
                for hop in references:hop["enabled"]=enabled.get()
                if enabled.get() and not references:self.hop_data["after"].append({"type":"xray","xrayId":entry["id"],"enabled":True})
                for side in ("before","after"):self.render_hops(side)
            ttk.Checkbutton(row,variable=enabled,command=toggle).pack(side="left")
            ttk.Button(row,text=entry["name"]+" · Settings",command=lambda entry=entry:self.open_xray(entry)).pack(side="left",fill="x",expand=True)
            for side,label in [("before","Before"),("after","After")]:
                ttk.Button(row,text=label,command=lambda entry=entry,side=side:self.add_xray_hop(entry,side)).pack(side="left")
            ttk.Button(row,text="×",width=2,command=lambda entry=entry:self.delete_xray(entry)).pack(side="left")
        if not self.xray_data:ttk.Label(self.xray_box,text="Import a JSON file or paste a share link to add an Xray.").pack(anchor="w")
        if self.child:
            for child in self.xray_box.winfo_children()[1:]:self.lock_children(child,True)

    def add_xray_hop(self,entry,side):
        self.hop_data[side].append({"type":"xray","xrayId":entry["id"],"enabled":True})
        self.render_hops(side)
        self.render_xrays();self.persist_routing()

    def delete_xray(self,entry):
        if not messagebox.askyesno("Delete saved Xray","Remove this configuration and its chain references?",parent=self.root):return
        for side in ("before","after"):
            self.hop_data[side]=[hop for hop in self.hop_data[side] if hop.get("xrayId")!=entry["id"]]
            self.render_hops(side)
        self.xray_data.remove(entry)
        if self.selected_xray is entry:
            self.selected_xray=None
            for field in ("xrayName","xrayConfig","xrayExecutable","xrayOutboundTag"):self.fields[field].set("")
        self.render_xrays()

    def lock_children(self,parent,active):
        for child in parent.winfo_children():
            if isinstance(child,(ttk.Button,ttk.Checkbutton)):child.configure(state="disabled" if active else "normal")
            self.lock_children(child,active)

    def set_runtime_lock(self,active):
        for field in self.runtime_fields:field.configure(state="readonly" if active else "normal")
        for panel in self.hop_boxes.values():self.lock_children(panel,False)
        self.lock_children(self.xray_box,active)

    def field(self, pane, row, key, label, hidden=False):
        self.fields[key] = tk.StringVar()
        ttk.Label(pane, text=label).grid(row=row, column=0, sticky="w", padx=(0, 8))
        entry=ttk.Entry(pane, textvariable=self.fields[key], show="*" if hidden else "");entry.grid(row=row, column=1, sticky="ew", pady=3);self.runtime_fields.append(entry)

    def action(self, function):
        def wrapped():
            if self.library_busy:return
            try:
                function()
            except Exception as error:
                messagebox.showerror("Wayline", str(error), parent=self.root)
        return wrapped

    def populate(self, name):
        self.picker.delete(0, tk.END)
        names = list(self.profiles)
        for item in names:
            self.picker.insert(tk.END, item)
        if name in names:
            self.picker.selection_set(names.index(name))
        self.fill(name)

    def select(self, _event):
        if self.library_busy:return
        if self.picker.curselection():
            self.fill(self.picker.get(self.picker.curselection()[0]))

    def fill(self, name):
        self.selected = name
        self.child=self.sessions.get(name)
        profile = dict(self.client.FIELDS, **self.profiles.get(name, {}))
        self.selected_xray=None
        self.xray_data=[entry.copy() for entry in profile.get("xrays",[])]
        for key, field in self.fields.items():
            value = profile.get(key, "")
            if key in ("before", "after"):
                value = " ".join(map(self.client.format_hop, value))
            elif key == "dns":
                value = " ".join(value)
            elif key == "name":
                value = name or "VPN"
            field.set(value)
        self.mode.set(profile["mode"]);self.vpn_proxy.set(profile.get("vpnProxyEnabled",True));self.after_mode.set(profile.get("afterFilterMode","all"));self.after_apps=list(profile.get("afterFilterApps",[]));self.after_summary.set(f"{len(self.after_apps)} apps selected")
        self.domain_policies={k:json.loads(json.dumps(profile.get(k,{}))) for k in ("domainPolicy","afterDomainPolicy")};self.direct_dns=list(profile.get("directDns",[]))
        self.main_vpn.set(profile.get("mainVpnEnabled",True));self.reconnect.set(profile.get("autoReconnect",False))
        self.app_mode.set(profile.get("appFilterMode","all"));self.app_paths=list(profile.get("appFilterApps",[]));self.app_summary.set(f"{len(self.app_paths)} apps selected")
        for side in ("before", "after"):
            self.hop_data[side] = [hop.copy() for hop in profile[side]]
            self.render_hops(side)
        self.render_xrays()
        self.remember.set(False)
        self.set_runtime_lock(bool(self.child));self.connect_button.configure(state="disabled" if self.child else "normal");self.stop_button.configure(state="normal" if self.child else "disabled")

    def new(self):
        self.picker.selection_clear(0, tk.END)
        self.fill(None)

    def browse(self, key):
        filename = filedialog.askopenfilename(parent=self.root)
        if filename:
            self.fields[key].set(filename)

    def values(self):
        self.commit_xray()
        raw = {key: field.get().strip() for key, field in self.fields.items() if key != "password"}
        raw["mode"] = self.mode.get();raw["vpnProxyEnabled"]=self.vpn_proxy.get();raw["afterFilterMode"]=self.after_mode.get();raw["afterFilterApps"]=list(self.after_apps)
        raw.update(self.domain_policies);raw["directDns"]=list(self.direct_dns)
        raw["mainVpnEnabled"]=self.main_vpn.get()
        raw["autoReconnect"]=self.reconnect.get()
        raw["appFilterMode"]=self.app_mode.get();raw["appFilterApps"]=list(self.app_paths)
        raw["dns"] = raw["dns"].replace(",", " ").split()
        for side in ("before", "after"):
            raw[side] = self.hop_data[side]
        name = raw["name"]
        if not name or name in self.profiles and name != self.selected:
            raise ValueError("Choose a unique profile name.")
        profile = self.client.normalize(raw,allow_draft=True)
        profile["xrays"]=[entry.copy() for entry in self.xray_data]
        profile["subscriptions"]=self.profiles.get(self.selected,{}).get("subscriptions",[])
        profile["trustedCertificates"]=self.profiles.get(self.selected,{}).get("trustedCertificates",[]) if (profile["gateway"],profile["port"])==(self.profiles.get(self.selected,{}).get("gateway"),self.profiles.get(self.selected,{}).get("port")) else []
        profile["id"] = self.profiles.get(self.selected, {}).get("id", uuid4().hex)
        return name, profile

    def save(self):
        if self.child:return self.profiles[self.selected]
        name, profile = self.values()
        updated = self.profiles.copy()
        updated.pop(self.selected, None)
        updated[name] = profile
        self.client.save(updated)
        self.profiles = updated
        password, remember = self.fields["password"].get(), self.remember.get()
        self.populate(name)
        self.fields["password"].set(password)
        self.remember.set(remember)
        return profile

    def import_profile(self):
        path = filedialog.askopenfilename(parent=self.root, filetypes=[("Wayline JSON", "*.json"), ("All files", "*")])
        if path:
            name = simpledialog.askstring("Import profile", "Profile name (blank to use the file's name)", parent=self.root)
            if name is not None:
                self.client.import_profile(self.profiles, path, name.strip())
                self.populate(next(reversed(self.profiles)))

    def export_profile(self):
        name, profile = self.values()
        path = filedialog.asksaveasfilename(parent=self.root, defaultextension=".json", initialfile="wayline-profile.json")
        if path:
            data = dict(self.client.normalize(profile,portable=True), name=name)
            Path(path).write_text(json.dumps(data, indent=2) + "\n", encoding="utf-8")

    def forget(self):
        if self.selected:
            self.client.secret_tool("clear", self.profiles[self.selected]["id"])
            self.fields["password"].set("")
            self.remember.set(False)

    def show_monitor(self):
        dialog=tk.Toplevel(self.root);dialog.title("Traffic monitor");dialog.geometry("1000x580");dialog.minsize(720,440);panel=ttk.Frame(dialog,padding=20);panel.pack(fill="both",expand=True)
        ttk.Label(panel,text="Traffic monitor",font=("TkDefaultFont",22,"bold")).pack(anchor="w");summary=tk.StringVar(value="Waiting for device-VPN samples…");ttk.Label(panel,textvariable=summary,font=("TkDefaultFont",14)).pack(anchor="w",pady=12)
        bar=ttk.Frame(panel);bar.pack(fill="x",pady=8);enabled=tk.BooleanVar(value=self.monitor_enabled);paused=tk.BooleanVar()
        def toggle():self.monitor_enabled=enabled.get();self.monitor_path.parent.mkdir(parents=True,exist_ok=True);self.monitor_path.write_text("on" if self.monitor_enabled else "off")
        ttk.Checkbutton(bar,text="Collect on next connection",variable=enabled,command=toggle).pack(side="left");ttk.Checkbutton(bar,text="Pause display",variable=paused).pack(side="left",padx=20)
        columns=("app","profile","state","up","down","sent","received");table=ttk.Treeview(panel,columns=columns,show="headings",selectmode="browse");ids={}
        for name,title,width in zip(columns,("Application","Profile","State","↑ Upload","↓ Download","Sent","Received"),(190,120,100,110,110,100,100)):table.heading(name,text=title);table.column(name,width=width,minwidth=70,anchor="w")
        table.pack(fill="both",expand=True);scroll=ttk.Scrollbar(panel,orient="horizontal",command=table.xview);scroll.pack(fill="x");table.configure(xscrollcommand=scroll.set);detail=tk.StringVar(value="Select an application to see its full process path.");ttk.Label(panel,textvariable=detail,wraplength=900).pack(fill="x",pady=(8,0));table.bind("<<TreeviewSelect>>",lambda event:detail.set(next((key[1] for key,item in ids.items() if item in table.selection()),"")));ttk.Label(panel,text="Rows keep their positions. App payload counters are sampled; short flows may be missed. Unknown/shared owners remain explicit. No remote telemetry.",wraplength=900).pack(fill="x",pady=12);timer=[None]
        def stop_timer(event):
            if event.widget==dialog and timer[0] is not None:
                try:dialog.after_cancel(timer[0])
                except tk.TclError:pass
        dialog.bind("<Destroy>",stop_timer)
        def refresh():
            if not dialog.winfo_exists():return
            if not paused.get():
                total_up=total_down=0;seen=set()
                for name in self.sessions:
                    sample=self.traffic_samples.get(name,{});fresh=time.monotonic()-sample.get("_sampleTime",time.monotonic())<6
                    for row in sorted(sample.get("apps",[]),key=lambda r:r["app"].lower()):
                        key=(name,row["app"]);seen.add(key);up=row["upRate"] if fresh else 0;down=row["downRate"] if fresh else 0;total_up+=up;total_down+=down;values=(os.path.basename(row["app"]) if row["app"].startswith("/") else row["app"],name,"Active" if fresh else "Sample delayed",f"{up/1024:.1f} KiB/s",f"{down/1024:.1f} KiB/s",f"{row['upload']/1048576:.2f} MiB",f"{row['download']/1048576:.2f} MiB")
                        if key not in ids:ids[key]=table.insert("","end",values=values)
                        else:table.item(ids[key],values=values)
                for key,item in ids.items():
                    if key not in seen:table.set(item,"state","Finished");table.set(item,"up","0.0 KiB/s");table.set(item,"down","0.0 KiB/s")
                summary.set(f"↑ {total_up/1024:.1f} KiB/s    ↓ {total_down/1024:.1f} KiB/s · {len(self.sessions)} active profiles")
            timer[0]=dialog.after(1000,refresh)
        refresh()

    def disconnect_all(self):
        self.connection_generation+=1;self.retry_certificate=False;self.pending_switch=None
        for name,child in list(self.sessions.items()):self.stop_session(name,child)

    def shortcut_actions(self):return {"Connect":self.connect,"Disconnect":self.stop,"Disconnect all":self.disconnect_all,"Monitor":self.show_monitor,"Theme":self.toggle_theme}
    def install_shortcuts(self):
        self.shortcut_path=self.client.PROFILES.parent/"shortcuts.json"
        defaults={"Disconnect":"<Control-Shift-D>","Monitor":"<Control-Shift-M>"}
        try:bindings=json.loads(self.shortcut_path.read_text()) if self.shortcut_path.exists() else defaults
        except (ValueError,OSError):bindings=defaults
        for key in self.shortcut_bindings:self.root.unbind_all(key)
        self.shortcut_bindings=[]
        for name,gesture in bindings.items():
            if name not in self.shortcut_actions() or not gesture:continue
            try:self.root.bind_all(gesture,lambda event,name=name:(self.action(self.shortcut_actions()[name])(),"break")[1]);self.shortcut_bindings.append(gesture)
            except tk.TclError:pass
    def shortcut_settings(self):
        dialog=tk.Toplevel(self.root);dialog.title("Keyboard shortcuts");dialog.geometry("680x560");box=ttk.Frame(dialog,padding=24);box.pack(fill="both",expand=True);ttk.Label(box,text="Keyboard shortcuts",font=("TkDefaultFont",22,"bold")).pack(anchor="w",pady=(0,12));ttk.Label(box,text="These shortcuts work inside Wayline. Use Tk gestures such as <Control-Shift-D>. Desktop-wide shortcut registration depends on your Linux desktop and is not enabled here.",wraplength=520).pack();fields={}
        try:saved=json.loads(self.shortcut_path.read_text()) if self.shortcut_path.exists() else {}
        except (ValueError,OSError):saved={}
        for action in self.shortcut_actions():
            row=ttk.Frame(box,padding=12,relief="solid",borderwidth=1);row.pack(fill="x",pady=6);ttk.Label(row,text=action,width=19,font=("TkDefaultFont",11,"bold")).pack(side="left");value=tk.StringVar(value=saved.get(action,""));field=ttk.Entry(row,textvariable=value,width=25);field.pack(side="left",fill="x",expand=True);ttk.Label(row,text="App only").pack(side="right",padx=12);fields[action]=value
            def capture(event,value=value):
                if event.keysym in ("BackSpace","Delete"):value.set("");return "break"
                if event.state&4 or event.state&8:
                    if event.keysym in ("Control_L","Control_R","Alt_L","Alt_R","Shift_L","Shift_R"):return "break"
                    value.set("<"+("Control-" if event.state&4 else "")+("Alt-" if event.state&8 else "")+("Shift-" if event.state&1 else "")+event.keysym.upper()+">");return "break"
            field.bind("<KeyPress>",capture)
        def save():
            bindings={n:v.get().strip() for n,v in fields.items()};values=[v for v in bindings.values() if v]
            if len(set(values))!=len(values):raise ValueError("Shortcuts must be unique.")
            for value in values:
                if not value.startswith("<") or not value.endswith(">") or not any(mod in value for mod in ("Control-","Alt-")):raise ValueError("Use a Control/Alt gesture such as <Control-Shift-D>.")
                probe=self.root.bind(value,lambda e:None,add="+");self.root.unbind(value,probe)
            self.shortcut_path.parent.mkdir(parents=True,exist_ok=True);self.shortcut_path.write_text(json.dumps(bindings));self.install_shortcuts();dialog.destroy()
        ttk.Button(box,text="Save",command=self.action(save)).pack(pady=12)

    def persist_routing(self):
        if not self.child:self.save();return
        name=self.selected;profile=self.profiles[name];profile.update(appFilterMode=self.app_mode.get(),appFilterApps=list(self.app_paths),afterFilterMode=self.after_mode.get(),afterFilterApps=list(self.after_apps),directDns=list(self.direct_dns),**self.domain_policies)
        for side in ("before","after"):profile[side]=json.loads(json.dumps(self.hop_data[side]))
        self.client.normalize(profile);self.client.save(self.profiles)
        self.app_summary.set(f"{len(self.app_paths)} apps selected");self.after_summary.set(f"{len(self.after_apps)} apps selected")
        info=self.session_info.get(name,{});prior=info.get("config",{})
        if not prior:raise ValueError("This session cannot be restarted automatically; reconnect it once.")
        config=self.client.session_config(profile);config["password"]=prior.get("password","")
        for side in ("before","after"):
            for hop in config[side]:
                previous=next((old for old in prior.get(side,[]) if all(old.get(k)==hop.get(k) for k in ("type","host","port","username","xray"))),None)
                if previous is not None and "password" in previous:hop["password"]=previous["password"]
                elif hop.get("username"):
                    secret=simpledialog.askstring("Proxy password","Enter password for the new proxy hop",show="*",parent=self.root)
                    if secret is None:return
                    hop["password"]=secret
        config["monitorTraffic"]=self.monitor_enabled
        self.status.set("Applying routing…")
        previous=self.child;self.stop_session(name,previous);generation=self.connection_generation
        def wait():
            if self.closing or self.selected!=name or generation!=self.connection_generation:return
            if name in self.sessions:self.root.after(100,wait);return
            self.status.set("Connecting…");self.child=self.client.start_session(config,gui=True);self.sessions[name]=self.child;self.session_info[name]={"mode":config["mode"],"port":config["listenPort"],"proxyPort":config["listenPort"],"config":config};self.set_runtime_lock(True);self.connect_button.configure(state="disabled");self.stop_button.configure(state="normal");Thread(target=self.read_events,args=(self.child,name),daemon=True).start()
        self.root.after(100,wait)

    def vpn_switch_settings(self):
        dialog=tk.Toplevel(self.root);dialog.title("VPN switching settings");choice=tk.StringVar(value=self.vpn_conflict)
        for value,label in [("refuse","Refuse connection"),("switch","Switch automatically"),("ask","Ask before switching")]:ttk.Radiobutton(dialog,text=label,variable=choice,value=value).pack(anchor="w",padx=20,pady=8)
        def save():
            self.vpn_conflict=choice.get();self.vpn_conflict_path.parent.mkdir(parents=True,exist_ok=True);self.vpn_conflict_path.write_text(self.vpn_conflict);dialog.destroy()
        ttk.Button(dialog,text="Save",command=save).pack(pady=12)

    def connect(self):
        if self.child or self.library_busy:
            return
        conflicts=[name for name,info in self.session_info.items() if info["mode"]=="vpn" and name in self.sessions]
        if self.mode.get()=="vpn" and conflicts:
            if self.vpn_conflict not in ("switch","ask"):raise ValueError("Another profile uses VPN mode. Change VPN switching in Settings.")
            if self.vpn_conflict=="ask" and not messagebox.askyesno("Switch VPN connection?","Disconnect the current VPN and connect this profile?",parent=self.root):return
            if self.switch_pending is not None:return
            target=self.selected;generation=self.connection_generation
            for name in conflicts:self.stop_session(name,self.sessions[name])
            generation=self.connection_generation;self.switch_pending=target
            def wait():
                if self.closing or self.connection_generation!=generation or self.selected!=target:self.switch_pending=None;return
                if any(name in self.sessions for name in conflicts):self.root.after(100,wait);return
                self.switch_pending=None;self.action(self.connect)()
            self.root.after(100,wait);return
        profile = self.save()
        session = self.client.session_config(profile)
        session["monitorTraffic"]=self.monitor_enabled
        if self.once_fingerprint:
            session["certificateSha256"]=self.once_fingerprint
            self.once_fingerprint=""
        password=""
        if session["mainVpnEnabled"]:
            password = self.fields["password"].get() or self.client.secret_tool("lookup", profile["id"])
            if not password:
                password = simpledialog.askstring("VPN password", "Enter your VPN password.", show="*", parent=self.root)
            if not password:
                return
            session["password"] = password
        for side in ("before", "after"):
            for hop in session[side]:
                if hop.get("username"):
                    value = simpledialog.askstring("Proxy password", f"{side.title()} proxy at {hop['host']}",
                                                   show="*", parent=self.root)
                    if value is None:
                        return
                    hop["password"] = value
        if self.remember.get():
            self.client.secret_tool("store", profile["id"], password)
        self.fingerprint = ""
        self.active_listen_port=session["listenPort"]
        self.child = self.client.start_session(session, gui=True)
        self.sessions[self.selected]=self.child;self.session_info[self.selected]={"mode":session["mode"],"port":session["listenPort"],"proxyPort":session["listenPort"],"config":json.loads(json.dumps(session))}
        self.set_runtime_lock(True)
        self.status.set("Connecting…")
        self.connect_button.configure(state="disabled")
        self.stop_button.configure(state="normal")
        Thread(target=self.read_events, args=(self.child,self.selected), daemon=True).start()

    def show_sessions(self):
        dialog=tk.Toplevel(self.root);dialog.title("Active connections")
        for name,child in list(self.sessions.items()):
            info=self.session_info[name];row=ttk.Frame(dialog,padding=10);row.pack(fill="x")
            ttk.Label(row,text=f"{name} | {info['mode']} | proxy 127.0.0.1:{info['proxyPort']}").pack(side="left")
            ttk.Button(row,text="Disconnect",command=lambda child=child,name=name:self.stop_session(name,child)).pack(side="right")

    def read_events(self, child,name):
        try:
            with child.stdout:
                for line in child.stdout:
                    event=json.loads(line);event["session"]=name;self.events.put(event)
        except (OSError, ValueError) as error:
            self.events.put({"type": "error", "message": f"Could not read the engine output. {error}"})
        finally:
            self.client.close_session_input(child)
            self.events.put({"type": "exit", "message": f"Session ended ({child.wait()}).","session":name})

    def switch_combination(self):
        if self.child:
            target=self.selected;self.stop();self.pending_switch=target
        else:self.connect()

    def queue_connect(self):
        generation=self.connection_generation
        def start():
            if generation==self.connection_generation and not self.closing:self.action(self.connect)()
        self.root.after_idle(start)

    def stop_session(self,name,child):
        self.connection_generation+=1
        if name==self.selected:self.retry_certificate=False;self.pending_switch=None
        if name in self.session_info:self.session_info[name]["stopped"]=True
        self.client.close_session_input(child)

    def stop(self):
        self.connection_generation+=1;self.retry_certificate=False
        self.pending_switch=None
        if self.child:
            self.status.set("Disconnecting…")
            self.stop_button.configure(state="disabled")
            self.stop_session(self.selected,self.child)

    def close(self):
        if self.sessions:
            self.closing=True
            for child in list(self.sessions.values()):self.client.close_session_input(child)
        else:self.root.destroy()

    def copy_certificate(self):
        if self.fingerprint:
            self.root.clipboard_clear()
            self.root.clipboard_append(self.fingerprint)

    def poll(self):
        try:
            while True:
                event = self.events.get_nowait()
                if "library_error" in event:
                    self.library_busy=False
                    messagebox.showerror("Subscription",event["library_error"],parent=self.root);continue
                if "library" in event:
                    self.library_busy=False
                    name,profile,added,skipped=event["library"]
                    self.profiles[name]=profile;self.client.save(self.profiles)
                    if self.child:
                        if self.selected==name:self.selected_xray=None;self.xray_data=profile.get("xrays",[]);self.render_xrays()
                    else:self.populate(name)
                    self.status.set(f"{added} nodes added; {skipped} unsupported entries skipped. Add chosen nodes as hops.");continue
                name=event.get("session",self.selected)
                kind=event["type"]
                if kind=="readiness":kind="status";event["type"]="status"
                if kind=="status" and event.get("message")=="Connected":event["message"]="Tunnel ready · checking route"
                if kind=="traffic":
                    if name in self.sessions and not self.session_info.get(name,{}).get("stopped"):event["_sampleTime"]=time.monotonic();self.traffic_samples[name]=event
                    continue
                if kind=="retry" or kind=="status" and event.get("message")!="Connected":self.traffic_samples.pop(name,None)
                if kind in {"status","retry","stats","certificate"} and self.session_info.get(name,{}).get("stopped"):continue
                if kind=="listener":
                    if name in self.session_info:self.session_info[name].update(port=event["listenPort"],proxyPort=event["proxyPort"])
                    self.status.set(f"{name}: proxy 127.0.0.1:{event['proxyPort']} | {len(self.sessions)} sessions");continue
                if kind=="exit":
                    self.sessions.pop(name,None);self.session_info.pop(name,None);self.traffic_samples.pop(name,None)
                    if self.closing and not self.sessions:self.root.destroy();return
                if name!=self.selected:
                    self.log.configure(state="normal");self.log.insert(tk.END,f"[{name}] {event.get('message','')}\n");self.log.configure(state="disabled");continue
                if kind == "stats":
                    continue
                message = event["message"]
                if kind == "exit":
                    self.child = None
                    self.set_runtime_lock(False)
                    if self.closing:
                        continue
                    self.status.set("Disconnected")
                    self.connect_button.configure(state="normal")
                    self.stop_button.configure(state="disabled")
                    if getattr(self,"pending_switch",None):
                        target=self.pending_switch;self.pending_switch=None;self.fill(target);self.queue_connect()
                    if self.retry_certificate:
                        self.retry_certificate=False
                        self.queue_connect()
                elif kind == "status":
                    self.status.set(message)
                elif kind == "certificate":
                    self.fingerprint = event["sha256"]
                    message += "\nSHA-256 " + self.fingerprint
                    self.certificate_decision(self.fingerprint)
                self.log.configure(state="normal")
                self.log.insert(tk.END, message + "\n")
                self.log.see(tk.END)
                self.log.configure(state="disabled")
        except Empty:
            self.root.after(100, self.poll)


def run_gui(client):
    try:
        root = tk.Tk()
    except tk.TclError as error:
        raise ValueError("Could not open a display. Start Wayline without --gui for the terminal client.") from error
    WaylineWindow(root, client)
    root.mainloop()
    return 0
