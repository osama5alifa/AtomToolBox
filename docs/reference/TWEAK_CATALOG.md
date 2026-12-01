# Tweak catalog

Applies to version `0.2.7`. Generated on 2026-12-01 from `src/AtomToolbox/Atom.Toolbox.Infrastructure/Catalog/tweaks.json`.

| Column | Meaning |
|---|---|
| Apply / Revert | Action kinds run when the tweak is turned on / off, with counts. |
| Check | How CHECK STATE reads the live state. `registry` = native read-back of every apply value. `command` = the catalog `check` PowerShell command (exit code 0 = ON). See `02_ARCHITECTURE_AND_CORE.md` §4. |
| Undo | `no` = the tweak has no revert actions. Turning it off changes nothing. |

## WINDOWS & VISUAL OPTIMIZATIONS (`windows`, 90 tweaks)

| Id | Name | Admin | Apply | Revert | Check | Undo |
|---|---|---|---|---|---|---|
| `disable_telemetry` | DISABLE TELEMETRY | yes | registry 2, service 2 | registry 1, service 1 | command | yes |
| `disable_actioncenter` | DISABLE ACTIONCENTER | no | registry 1 | registry-delete 1 | registry | yes |
| `disable_background` | DISABLE BACKGROUND | no | registry 1 | registry 1 | registry | yes |
| `disable_cortana` | DISABLE CORTANA | yes | registry 2 | registry-delete 1 | registry | yes |
| `disable_defender` | DISABLE DEFENDER | yes | registry 2 | registry-delete 2 | registry | yes |
| `disable_extensions` | DISABLE EXTENSIONS | no | registry 1 | registry 1 | registry | yes |
| `disable_firewall` | DISABLE FIREWALL | yes | process 1 | process 1 | command | yes |
| `disable_hibernate` | DISABLE HIBERNATE | yes | powercfg 1 | powercfg 1 | command | yes |
| `disable_hidden` | DISABLE HIDDEN | no | registry 2 | registry 2 | registry | yes |
| `disable_remote` | DISABLE REMOTE | yes | registry 1 | registry 1 | registry | yes |
| `disable_restore` | DISABLE RESTORE | yes | registry 1 | registry 1 | registry | yes |
| `disable_search` | DISABLE SEARCH | yes | service 2 | service 2 | command | yes |
| `disable_sleep` | DISABLE SLEEP | yes | powercfg 3 | powercfg 2 | command | yes |
| `disable_storeauto` | DISABLE STOREAUTO | yes | registry 1 | registry 1 | registry | yes |
| `disable_xbox` | DISABLE XBOX | yes | service 6 | service 3 | command | yes |
| `high_performance` | HIGH PERFORMANCE | yes | powercfg 1 | powercfg 1 | command | yes |
| `disable_cstates` | DISABLE CSTATES | yes | powercfg 2 | powercfg 2 | command | yes |
| `processor_priority` | PROCESSOR PRIORITY | yes | registry 1 | registry 1 | registry | yes |
| `disable_core_parking` | DISABLE CORE PARKING | yes | powercfg 2 | powercfg 2 | command | yes |
| `disable_boost` | DISABLE BOOST | yes | powercfg 2 | powercfg 2 | command | yes |
| `disable_cooling` | DISABLE COOLING | yes | powercfg 2 | powercfg 2 | command | yes |
| `disable_hetero` | DISABLE HETERO | yes | registry 1 | registry-delete 1 | registry | yes |
| `disable_idle` | DISABLE IDLE | yes | powercfg 2 | powercfg 2 | command | yes |
| `disable_maxstate` | DISABLE MAXSTATE | yes | powercfg 2 | powercfg 2 | command | yes |
| `disable_minstate` | DISABLE MINSTATE | yes | powercfg 2 | powercfg 2 | command | yes |
| `disable_mitigations` | DISABLE MITIGATIONS | yes | registry 2 | registry 2 | registry | yes |
| `disable_pwrthrottle` | DISABLE PWRTHROTTLE | yes | registry 1 | registry 1 | registry | yes |
| `disable_virt` | DISABLE VIRT | yes | registry 1 | registry 1 | registry | yes |
| `disable_sechealth` | DISABLE SECHEALTH | yes | service 2 | service 2 | command | yes |
| `disable_speech` | DISABLE SPEECH | no | registry 1 | registry 1 | registry | yes |
| `disable_copilot` | DISABLE COPILOT | no | registry 1 | registry 1 | registry | yes |
| `disable_recall` | DISABLE RECALL | yes | registry 1 | registry 1 | registry | yes |
| `disable_widgets_win11` | DISABLE WIDGETS WIN11 | yes | registry 1 | registry 1 | registry | yes |
| `disable_edge_bg_win11` | DISABLE EDGE BACKGROUND WIN11 | yes | registry 1 | registry 1 | registry | yes |
| `disable_onedrive_win11` | DISABLE ONEDRIVE WIN11 | no | registry 1 | registry 1 | registry | yes |
| `remove_teams` | REMOVE TEAMS | no | powershell 1 | — | command | no |
| `remove_phone_link` | REMOVE PHONE LINK | no | powershell 1 | — | command | no |
| `disable_spotlight` | DISABLE SPOTLIGHT | no | registry 1 | registry 1 | registry | yes |
| `disable_suggested_content` | DISABLE SUGGESTED CONTENT | no | registry 1 | registry 1 | registry | yes |
| `disable_stickers` | DISABLE STICKERS | yes | registry 1 | registry 1 | registry | yes |
| `disable_tabs_explorer` | DISABLE TABS EXPLORER | no | registry 1 | registry 1 | registry | yes |
| `remove_chat` | REMOVE CHAT | yes | registry 1 | registry 1 | registry | yes |
| `remove_dev_home` | REMOVE DEV HOME | no | powershell 1 | — | command | no |
| `disable_co_creator` | DISABLE CO CREATOR | no | registry 1 | registry 1 | registry | yes |
| `enable_compact_mode` | ENABLE COMPACT MODE | no | registry 1 | registry 1 | registry | yes |
| `left_align_taskbar_win11` | LEFT ALIGN TASKBAR WIN11 | no | registry 1 | registry 1 | registry | yes |
| `disable_start_recommended` | DISABLE START RECOMMENDED | no | registry 1 | registry 1 | registry | yes |
| `disable_snap_layouts` | DISABLE SNAP LAYOUTS | no | registry 1 | registry 1 | registry | yes |
| `disable_search_highlights` | DISABLE SEARCH HIGHLIGHTS | no | registry 1 | registry 1 | registry | yes |
| `disable_animations` | DISABLE ANIMATIONS | no | registry 2 | registry 2 | registry | yes |
| `disable_transparency` | DISABLE TRANSPARENCY | no | registry 1 | registry 1 | registry | yes |
| `disable_shadows` | DISABLE WINDOW SHADOWS | no | registry 1 | registry 1 | registry | yes |
| `disable_snap` | DISABLE WINDOW SNAP | no | registry 2 | registry 2 | registry | yes |
| `performance_mode` | PERFORMANCE MODE | no | registry 1 | registry 1 | registry | yes |
| `disable_thumb_preview` | DISABLE THUMBNAIL PREVIEW | no | registry 1 | registry 1 | registry | yes |
| `disable_aero_peek` | DISABLE AERO PEEK | no | registry 1 | registry 1 | registry | yes |
| `disable_menu_anim` | DISABLE MENU ANIMATIONS | no | registry 1 | registry 1 | registry | yes |
| `disable_combo_anim` | DISABLE COMBOBOX ANIMATION | no | registry 1 | registry-delete 1 | registry | yes |
| `disable_tooltip_anim` | DISABLE TOOLTIP ANIMATION | no | registry 1 | registry 1 | registry | yes |
| `disable_cursor_shadow` | DISABLE CURSOR SHADOW | no | registry 1 | registry 1 | registry | yes |
| `disable_listbox_smooth` | DISABLE LISTBOX SMOOTH SCROLL | no | registry 1 | registry 1 | registry | yes |
| `disable_font_smoothing` | DISABLE FONT SMOOTHING | no | registry 1 | registry 1 | registry | yes |
| `disable_taskbar_glow` | DISABLE TASKBAR GLOW | no | registry 1 | registry 1 | registry | yes |
| `disable_window_border` | DISABLE WINDOW BORDER SHADOW | no | registry 1 | registry 1 | registry | yes |
| `best_performance` | SET VISUAL EFFECTS TO BEST PERFORMANCE | no | registry 7 | registry 7 | registry | yes |
| `enable_end_task` | ENABLE END TASK WITH RIGHT CLICK | no | registry 1 | registry 1 | registry | yes |
| `disable_folder_discovery` | DISABLE AUTOMATIC FOLDER DISCOVERY | no | registry 1 | registry-delete 1 | registry | yes |
| `disable_home_gallery` | DISABLE FILE EXPLORER HOME & GALLERY | no | registry 2 | registry 2 | registry | yes |
| `enable_classic_menu` | ENABLE RIGHT-CLICK CLASSIC MENU | no | registry 1 | registry-delete 1 | registry | yes |
| `enable_start_layout` | ENABLE START MENU PREVIOUS LAYOUT | no | registry 1 | registry 1 | registry | yes |
| `disable_start_bing` | DISABLE START MENU BING SEARCH | no | registry 1 | registry 1 | registry | yes |
| `enable_dark_theme` | ENABLE DARK THEME | no | registry 2 | registry 2 | registry | yes |
| `set_taskbar_left` | SET TASKBAR ICONS LEFT | no | registry 1 | registry 1 | registry | yes |
| `hide_taskbar_search` | HIDE TASKBAR SEARCH ICON | no | registry 1 | registry 1 | registry | yes |
| `hide_taskbar_taskview` | HIDE TASKBAR TASK VIEW ICON | no | registry 1 | registry 1 | registry | yes |
| `enable_numlock` | ENABLE NUM LOCK ON STARTUP | no | registry 1 | registry 1 | registry | yes |
| `enable_scrollbars` | ENABLE SCROLLBARS ALWAYS VISIBLE | no | registry 1 | registry 1 | registry | yes |
| `disable_sticky_keys` | DISABLE STICKY KEYS | no | registry 1 | registry 1 | registry | yes |
| `enable_battery_pct` | ENABLE BATTERY PERCENTAGE | no | registry 1 | registry 1 | registry | yes |
| `set_services_manual` | SET SERVICES TO MANUAL | yes | service 14 | service 14 | command | yes |
| `debloat_edge` | DEBLOAT MICROSOFT EDGE | yes | registry 20 | registry 20 | registry | yes |
| `remove_edge` | REMOVE MICROSOFT EDGE | yes | powershell 1 | — | command | no |
| `remove_onedrive` | REMOVE MICROSOFT ONEDRIVE | yes | batch 1 | — | command | no |
| `disable_wpbt` | DISABLE WPBT | yes | registry 1 | registry-delete 1 | registry | yes |
| `disable_razer_auto` | DISABLE RAZER AUTO-INSTALL | yes | registry 1 | registry-delete 1 | registry | yes |
| `disable_svchost_splitting` | DISABLE SVCHOST SPLITTING | yes | powershell 1 | registry 1 | command | yes |
| `disable_bitlocker` | DISABLE BITLOCKER | yes | powershell 1 | — | command | no |
| `disable_reserved_storage` | DISABLE RESERVED STORAGE | yes | process 1 | process 1 | command | yes |
| `prevent_device_companion` | PREVENT DEVICE COMPANION APPS | yes | registry 1 | registry-delete 1 | registry | yes |
| `disable_delivery_optimization` | DISABLE DELIVERY OPTIMIZATION | yes | registry 1 | registry-delete 1 | registry | yes |

## GAMING OPTIMIZATIONS (`gaming`, 15 tweaks)

| Id | Name | Admin | Apply | Revert | Check | Undo |
|---|---|---|---|---|---|---|
| `timer_resolution` | TIMER RESOLUTION | yes | process 2 | process 2 | command | yes |
| `game_mode` | ENABLE GAME MODE | no | registry 1 | registry 1 | registry | yes |
| `hags` | ENABLE HAGS | yes | registry 1 | registry 1 | registry | yes |
| `disable_fullscreen_optimizations` | DISABLE FULLSCREEN OPTIMIZATIONS | no | registry 2 | registry 2 | registry | yes |
| `disable_game_dvr` | DISABLE GAME DVR | yes | registry 1 | registry 1 | registry | yes |
| `disable_game_bar` | DISABLE GAME BAR | yes | registry 1 | registry 1 | registry | yes |
| `disable_memory_integrity` | DISABLE MEMORY INTEGRITY | yes | registry 1 | registry 1 | registry | yes |
| `disable_vbs` | DISABLE VBS | yes | registry 1 | registry 1 | registry | yes |
| `enable_vrr` | ENABLE VRR | yes | registry 1 | registry 1 | registry | yes |
| `optimize_games` | OPTIMIZE GAMES | yes | process 1 | process 1 | command | yes |
| `msi_mode` | ENABLE MSI MODE | yes | powershell 1 | powershell 1 | command | yes |
| `disable_hpet` | DISABLE HPET | yes | process 2 | process 2 | command | yes |
| `disable_spectre_meltdown` | DISABLE SPECTRE MELTDOWN | yes | registry 2 | registry 2 | registry | yes |
| `disable_tpm` | DISABLE TPM | yes | registry 1 | registry 1 | registry | yes |
| `disable_prefetch` | DISABLE PREFETCH | yes | registry 1 | registry 1 | registry | yes |

## GPU CONFIGURATIONS (`gpu`, 28 tweaks)

| Id | Name | Admin | Apply | Revert | Check | Undo |
|---|---|---|---|---|---|---|
| `gpu_perf_mode` | GPU PERFORMANCE MODE | yes | registry 1 | registry 1 | registry | yes |
| `disable_fxaa` | DISABLE POST-PROCESS FX | no | registry 1 | registry 1 | registry | yes |
| `disable_gpu_power_save` | DISABLE GPU POWER SAVING | yes | powercfg 2 | powercfg 2 | command | yes |
| `disable_vsync` | DISABLE VSYNC | no | registry 1 | registry-delete 1 | registry | yes |
| `gpu_priority` | GPU PRIORITY MODE | yes | registry 1 | registry-delete 1 | registry | yes |
| `disable_gpu_timeout` | DISABLE GPU TIMEOUT | yes | registry 1 | registry 1 | registry | yes |
| `force_multi_gpu` | FORCE MULTI-GPU MODE | yes | registry 1 | registry-delete 1 | registry | yes |
| `enable_gpu_accel` | ENABLE GPU ACCELERATION | no | registry 1 | registry 1 | registry | yes |
| `gpu_tdr_delay` | GPU TDR DELAY EXTEND | yes | registry 1 | registry 1 | registry | yes |
| `disable_storage_sense` | DISABLE STORAGE SENSE | yes | registry 1 | registry 1 | registry | yes |
| `disable_tray_notifications` | DISABLE SYSTEM TRAY NOTIFICATIONS | no | registry 1 | registry 1 | registry | yes |
| `enable_bsod_verbose` | ENABLE BSOD VERBOSE MODE | yes | registry 1 | registry 1 | registry | yes |
| `enable_cross_device` | ENABLE CROSS-DEVICE RESUME | no | registry 1 | registry 1 | registry | yes |
| `disable_logon_blur` | DISABLE LOGON ACRYLIC BLUR | yes | registry 1 | registry 1 | registry | yes |
| `enable_logon_verbose` | ENABLE LOGON VERBOSE MODE | yes | registry 1 | registry 1 | registry | yes |
| `disable_outlook_new` | DISABLE NEW OUTLOOK | no | registry 1 | registry 1 | registry | yes |
| `disable_mouse_accel` | DISABLE MOUSE ACCELERATION | no | registry 3 | registry 3 | registry | yes |
| `disable_multiplane_overlay` | DISABLE MULTIPLANE OVERLAY (COMPATIBILITY) | yes | registry 1 | registry-delete 1 | registry | yes |
| `disable_s0_network` | DISABLE S0 SLEEP NETWORK | yes | registry 1 | registry 1 | registry | yes |
| `enable_s3_sleep` | ENABLE S3 SLEEP (DISABLE S0) | yes | registry 1 | registry-delete 1 | registry | yes |
| `disable_settings_home` | DISABLE SETTINGS HOME PAGE | no | registry 1 | registry 1 | registry | yes |
| `disable_fullscreen_opt` | DISABLE FULLSCREEN OPTIMIZATIONS | no | registry 2 | registry 2 | registry | yes |
| `set_utc_time` | SET TIME TO UTC | yes | registry 1 | registry-delete 1 | registry | yes |
| `disable_rdp_warnings` | DISABLE RDP UNSIGNED FILE WARNINGS | no | registry 1 | registry 1 | registry | yes |
| `disable_defender` | DISABLE WINDOWS DEFENDER | yes | registry 2 | registry-delete 2 | registry | yes |
| `disable_firewall` | DISABLE WINDOWS FIREWALL | yes | process 1 | process 1 | command | yes |
| `disable_remote_assist` | DISABLE REMOTE ASSISTANCE | yes | registry 1 | registry 1 | registry | yes |
| `disable_multiplane_overlay_full` | DISABLE MULTIPLANE OVERLAY (FULL) | yes | registry 2 | registry-delete 2 | registry | yes |

## POWER & USB MANAGEMENT (`power`, 20 tweaks)

| Id | Name | Admin | Apply | Revert | Check | Undo |
|---|---|---|---|---|---|---|
| `disk_timeout` | DISABLE DISK TIMEOUT | yes | powercfg 2 | powercfg 2 | command | yes |
| `display_timeout` | DISABLE DISPLAY TIMEOUT | yes | powercfg 2 | powercfg 2 | command | yes |
| `ultimate_power` | ULTIMATE PERFORMANCE PLAN | yes | power-scheme 1 | powercfg 1 | command | yes |
| `disable_wifi_sense` | DISABLE WIFI SENSING | yes | registry 1 | registry 1 | registry | yes |
| `disable_adaptive_bright` | DISABLE ADAPTIVE BRIGHTNESS | yes | powercfg 2 | powercfg 2 | command | yes |
| `disable_hybrid_sleep` | DISABLE HYBRID SLEEP | yes | powercfg 2 | powercfg 2 | command | yes |
| `power_button_action` | POWER BUTTON ACTION | yes | powercfg 2 | powercfg 2 | command | yes |
| `lid_close_action` | LID CLOSE ACTION | yes | powercfg 2 | powercfg 2 | command | yes |
| `disable_hiberboot` | DISABLE HIBERBOOT | yes | powercfg 1 | powercfg 1 | command | yes |
| `enable_fast_startup` | ENABLE FAST STARTUP | yes | registry 1 | registry 1 | registry | yes |
| `disable_wake_timers` | DISABLE WAKE TIMERS | yes | powercfg 2 | powercfg 2 | command | yes |
| `disable_connected_standby` | DISABLE CONNECTED STANDBY | yes | registry 1 | registry 1 | registry | yes |
| `disable_bw_saving` | DISABLE BANDWIDTH SAVING | yes | registry 1 | registry 1 | registry | yes |
| `disable_throttle_state` | DISABLE THROTTLE STATE | yes | powercfg 2 | powercfg 2 | command | yes |
| `disable_usb_power_save` | DISABLE USB POWER SAVING | yes | powercfg 3 | powercfg 3 | command | yes |
| `disable_selective_suspend` | DISABLE USB SELECTIVE SUSPEND | yes | registry 1 | registry 1 | registry | yes |
| `usb_dma` | USB DMA PROTECTION | yes | registry 1 | registry-delete 1 | registry | yes |
| `disable_sleep` | DISABLE SLEEP MODE | yes | powercfg 3 | powercfg 2 | command | yes |
| `disable_hibernate` | DISABLE HIBERNATION | yes | powercfg 1 | powercfg 1 | command | yes |
| `disable_store_auto` | DISABLE STORE AUTO-UPDATE | yes | registry 1 | registry 1 | registry | yes |

## NETWORK & LATENCY (`network`, 12 tweaks)

| Id | Name | Admin | Apply | Revert | Check | Undo |
|---|---|---|---|---|---|---|
| `disable_teredo` | DISABLE TEREDO | yes | process 1 | process 1 | command | yes |
| `disable_ipv6` | DISABLE IPV6 | yes | registry 1 | registry 1 | registry | yes |
| `prefer_ipv4` | PREFER IPV4 OVER IPV6 | yes | registry 1 | registry 1 | registry | yes |
| `disable_nagle` | DISABLE NAGLES ALGORITHM | yes | powershell 1 | powershell 1 | command | yes |
| `enable_tcp_nodelay` | ENABLE TCP NODELAY | yes | registry 1 | registry-delete 1 | registry | yes |
| `disable_rss` | DISABLE RSS | yes | process 1 | process 1 | command | yes |
| `disable_rsc` | DISABLE RSC | yes | process 1 | process 1 | command | yes |
| `disable_autotuninglevel` | DISABLE AUTOTUNINGLEVEL | yes | process 1 | process 1 | command | yes |
| `disable_qos` | DISABLE QOS PACKET SCHEDULER | yes | registry 1 | registry-delete 1 | registry | yes |
| `use_cloudflare_dns` | USE CLOUDFLARE DNS | no | powershell 1 | powershell 1 | command | yes |
| `disable_ecn` | DISABLE ECN | yes | process 1 | process 1 | command | yes |
| `disable_timestamps` | DISABLE TCP TIMESTAMPS | yes | process 1 | process 1 | command | yes |

## PRIVACY SETTINGS (`privacy`, 29 tweaks)

| Id | Name | Admin | Apply | Revert | Check | Undo |
|---|---|---|---|---|---|---|
| `privacy_location` | DISABLE LOCATION ACCESS | no | registry 1 | registry 1 | registry | yes |
| `privacy_camera` | DISABLE CAMERA ACCESS | no | registry 1 | registry 1 | registry | yes |
| `privacy_microphone` | DISABLE MICROPHONE ACCESS | no | registry 1 | registry 1 | registry | yes |
| `privacy_notifications` | DISABLE NOTIFICATIONS ACCESS | no | registry 1 | registry 1 | registry | yes |
| `privacy_account_info` | DISABLE ACCOUNT INFO ACCESS | no | registry 1 | registry 1 | registry | yes |
| `privacy_contacts` | DISABLE CONTACTS ACCESS | no | registry 1 | registry 1 | registry | yes |
| `privacy_calendar` | DISABLE CALENDAR ACCESS | no | registry 1 | registry 1 | registry | yes |
| `privacy_phone_calls` | DISABLE PHONE CALLS ACCESS | no | registry 1 | registry 1 | registry | yes |
| `privacy_call_history` | DISABLE CALL HISTORY ACCESS | no | registry 1 | registry 1 | registry | yes |
| `privacy_email` | DISABLE EMAIL ACCESS | no | registry 1 | registry 1 | registry | yes |
| `privacy_tasks` | DISABLE TASKS ACCESS | no | registry 1 | registry 1 | registry | yes |
| `privacy_messaging` | DISABLE MESSAGING ACCESS | no | registry 1 | registry 1 | registry | yes |
| `privacy_radios` | DISABLE RADIOS ACCESS | no | registry 1 | registry 1 | registry | yes |
| `privacy_bluetooth` | DISABLE BLUETOOTH SYNC ACCESS | no | registry 1 | registry 1 | registry | yes |
| `privacy_app_diagnostics` | DISABLE APP DIAGNOSTICS ACCESS | no | registry 1 | registry 1 | registry | yes |
| `privacy_documents` | DISABLE DOCUMENTS LIBRARY ACCESS | no | registry 1 | registry 1 | registry | yes |
| `privacy_pictures` | DISABLE PICTURES LIBRARY ACCESS | no | registry 1 | registry 1 | registry | yes |
| `privacy_videos` | DISABLE VIDEOS LIBRARY ACCESS | no | registry 1 | registry 1 | registry | yes |
| `privacy_filesystem` | DISABLE FILE SYSTEM ACCESS | no | registry 1 | registry 1 | registry | yes |
| `privacy_eyetracker` | DISABLE EYE TRACKER ACCESS | no | registry 1 | registry 1 | registry | yes |
| `privacy_activity` | DISABLE ACTIVITY HISTORY ACCESS | no | registry 1 | registry 1 | registry | yes |
| `privacy_screenshots` | DISABLE SCREENSHOT BORDER ACCESS | no | registry 1 | registry 1 | registry | yes |
| `privacy_background_apps` | DISABLE BACKGROUND APPS | no | registry 1 | registry 1 | registry | yes |
| `disable_activity_history` | DISABLE ACTIVITY HISTORY | yes | registry 3 | registry 3 | registry | yes |
| `disable_store_search` | DISABLE STORE RECOMMENDED SEARCH | no | registry 1 | registry 1 | registry | yes |
| `disable_location_tracking` | DISABLE LOCATION TRACKING | yes | registry 2, service 1 | registry-delete 1, registry 1, service 1 | command | yes |
| `disable_consumer_features` | DISABLE CONSUMER FEATURES | no | registry 12 | registry 12 | registry | yes |
| `enable_adobe_block` | ENABLE ADOBE URL BLOCK LIST | yes | registry 3 | registry-delete 1 | registry | yes |
| `disable_windows_ai` | DISABLE & REMOVE WINDOWS AI | yes | registry 4, powershell 1 | — | command | no |

## PERSONALIZE & APPEARANCE (`personalize`, 21 tweaks)

| Id | Name | Admin | Apply | Revert | Check | Undo |
|---|---|---|---|---|---|---|
| `tb_tint` | TASKBAR & START ACCENT TINT | no | registry 1 | registry 1 | registry | yes |
| `dwm_tint` | DWM ACCENT MIRROR FLAG | no | registry 1 | registry 1 | registry | yes |
| `accent_blue` | ACCENT COLOR: WINDOWS BLUE | no | accent 1 | accent 1 | command | yes |
| `accent_teal` | ACCENT COLOR: TEAL | no | accent 1 | accent 1 | command | yes |
| `accent_green` | ACCENT COLOR: GREEN | no | accent 1 | accent 1 | command | yes |
| `accent_lime` | ACCENT COLOR: LIME | no | accent 1 | accent 1 | command | yes |
| `accent_gold` | ACCENT COLOR: GOLD | no | accent 1 | accent 1 | command | yes |
| `accent_orange` | ACCENT COLOR: ORANGE | no | accent 1 | accent 1 | command | yes |
| `accent_red` | ACCENT COLOR: RED | no | accent 1 | accent 1 | command | yes |
| `accent_pink` | ACCENT COLOR: PINK | no | accent 1 | accent 1 | command | yes |
| `accent_purple` | ACCENT COLOR: PURPLE | no | accent 1 | accent 1 | command | yes |
| `accent_gray` | ACCENT COLOR: GRAPHITE | no | accent 1 | accent 1 | command | yes |
| `small_icons` | SMALL TASKBAR BUTTONS | no | registry 1, powershell 1 | registry 1, powershell 1 | command | yes |
| `taskbar_no_combine` | TASKBAR: NEVER COMBINE BUTTONS | no | registry 1 | registry 1 | registry | yes |
| `clock_seconds` | CLOCK WITH SECONDS | no | registry 1 | registry 1 | registry | yes |
| `tray_all_icons` | TRAY: ALWAYS SHOW ALL ICONS | no | registry 1 | registry 1 | registry | yes |
| `start_recent` | START: RECENTLY OPENED ITEMS | no | registry 1 | registry 1 | registry | yes |
| `start_frequent` | START: MOST USED APPS | no | registry 1 | registry 1 | registry | yes |
| `desk_thispc` | DESKTOP ICON: THIS PC | no | registry 1 | registry 1 | registry | yes |
| `desk_recyclebin` | DESKTOP ICON: RECYCLE BIN | no | registry 1 | registry 1 | registry | yes |
| `desk_userfiles` | DESKTOP ICON: USER'S FILES | no | registry 1 | registry 1 | registry | yes |

## BRAVE BROWSER DEBLOAT (`brave`, 19 tweaks)

| Id | Name | Admin | Apply | Revert | Check | Undo |
|---|---|---|---|---|---|---|
| `disable_rewards` | DISABLE BRAVE REWARDS | yes | registry 1 | registry 1 | registry | yes |
| `disable_wallet` | DISABLE BRAVE WALLET | yes | registry 1 | registry 1 | registry | yes |
| `disable_vpn` | DISABLE BRAVE VPN | yes | registry 1 | registry 1 | registry | yes |
| `disable_ai_chat` | DISABLE BRAVE AI CHAT | yes | registry 1 | registry 1 | registry | yes |
| `disable_stats_ping` | DISABLE BRAVE STATS PING | yes | registry 1 | registry 1 | registry | yes |
| `disable_metrics` | DISABLE METRICS REPORTING | yes | registry 1 | registry 1 | registry | yes |
| `disable_search_suggest` | DISABLE SEARCH SUGGESTIONS | yes | registry 1 | registry 1 | registry | yes |
| `disable_error_pages` | DISABLE ALTERNATE ERROR PAGES | yes | registry 1 | registry 1 | registry | yes |
| `disable_network_prediction` | DISABLE NETWORK PREDICTION | yes | registry 1 | registry 1 | registry | yes |
| `disable_background_mode` | DISABLE BACKGROUND MODE | yes | registry 1 | registry 1 | registry | yes |
| `disable_sync` | DISABLE SYNC | yes | registry 1 | registry 1 | registry | yes |
| `disable_password_manager` | DISABLE PASSWORD MANAGER | yes | registry 1 | registry 1 | registry | yes |
| `disable_autofill_address` | DISABLE AUTOFILL ADDRESS | yes | registry 1 | registry 1 | registry | yes |
| `disable_autofill_card` | DISABLE AUTOFILL CREDIT CARD | yes | registry 1 | registry 1 | registry | yes |
| `set_homepage_newtab` | SET HOMEPAGE TO NEW TAB | yes | registry 1 | registry 1 | registry | yes |
| `set_restore_newtab` | SET RESTORE ON STARTUP TO NEW TAB | yes | registry 1 | registry 1 | registry | yes |
| `enable_safe_browsing` | ENABLE SAFE BROWSING | yes | registry 1 | registry 1 | registry | yes |
| `enable_https_only` | ENABLE HTTPS ONLY MODE | yes | registry 1 | registry-delete 1 | registry | yes |
| `apply_all_debloat` | APPLY ALL DEBLOAT SETTINGS | yes | registry 18 | registry 17, registry-delete 1 | registry | yes |

Total: 234 tweaks on 8 pages.
