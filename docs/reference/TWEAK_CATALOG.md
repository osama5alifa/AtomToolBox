# Tweak catalog

Applies to version `0.2.8`. Generated on 2026-12-22 from `src/AtomToolbox/Atom.Toolbox.Infrastructure/Catalog/tweaks.json`.

| Column | Meaning |
|---|---|
| Apply | Action kinds run when the tweak is turned on, with counts. |
| General undo | Action kinds run when the tweak is turned off and no saved state exists. With a saved state the app puts that back instead. See `02_ARCHITECTURE_AND_CORE.md` §4.1. |
| Check | How CHECK STATE reads the live state. `registry` = read-back of every value. `setting` = the service, power, boot or network setting is read. `command` = the catalog `check` PowerShell command (exit code 0 = ON). |
| Undo | `no` = the app does not bring it back. `saved state only` = there is no general undo. `settings only` = removed apps do not come back. |
| Asks | `yes` = the app shows a warning and asks before it turns the tweak on. |

## WINDOWS & VISUAL OPTIMIZATIONS (`windows`, 90 tweaks)

| Id | Name | Admin | Apply | General undo | Check | Undo | Asks |
|---|---|---|---|---|---|---|---|
| `disable_telemetry` | DISABLE TELEMETRY | yes | registry 2, service 2 | registry-delete 2, service 2 | setting | yes | no |
| `disable_actioncenter` | DISABLE ACTIONCENTER | no | registry 1 | registry-delete 1 | registry | yes | no |
| `disable_background` | DISABLE BACKGROUND | no | registry 1 | registry-delete 1 | registry | yes | no |
| `disable_cortana` | DISABLE CORTANA | yes | registry 2 | registry-delete 2 | registry | yes | no |
| `disable_defender` | DISABLE DEFENDER | yes | registry 2 | registry-delete 2 | registry | yes | yes |
| `disable_extensions` | DISABLE EXTENSIONS | no | registry 1 | registry 1 | registry | yes | no |
| `disable_firewall` | DISABLE FIREWALL | yes | process 1 | process 1 | setting | yes | yes |
| `disable_hibernate` | DISABLE HIBERNATE | yes | powercfg 1 | powercfg 1 | setting | yes | no |
| `disable_hidden` | DISABLE HIDDEN | no | registry 2 | registry 2 | registry | yes | no |
| `disable_remote` | DISABLE REMOTE | yes | registry 1 | — | registry | saved state only | no |
| `disable_restore` | DISABLE RESTORE | yes | registry 1 | registry-delete 1 | registry | yes | yes |
| `disable_search` | DISABLE SEARCH | yes | service 2 | service 2 | setting | yes | no |
| `disable_sleep` | DISABLE SLEEP | yes | powercfg 3 | powercfg 3 | setting | yes | no |
| `disable_storeauto` | DISABLE STOREAUTO | yes | registry 1 | registry-delete 1 | registry | yes | yes |
| `disable_xbox` | DISABLE XBOX | yes | service 6 | service 3 | setting | yes | no |
| `high_performance` | HIGH PERFORMANCE | yes | powercfg 1 | powercfg 1 | setting | yes | no |
| `disable_cstates` | DISABLE CSTATES | yes | powercfg 2 | powercfg 2 | setting | yes | no |
| `processor_priority` | PROCESSOR PRIORITY | yes | registry 1 | registry 1 | registry | yes | no |
| `disable_core_parking` | DISABLE CORE PARKING | yes | powercfg 2 | powercfg 2 | setting | yes | no |
| `disable_boost` | DISABLE BOOST | yes | powercfg 2 | powercfg 2 | setting | yes | no |
| `disable_cooling` | DISABLE COOLING | yes | powercfg 2 | powercfg 2 | setting | yes | no |
| `disable_hetero` | DISABLE HETERO | yes | registry 1 | registry-delete 1 | registry | yes | no |
| `disable_idle` | DISABLE IDLE | yes | powercfg 2 | powercfg 2 | setting | yes | no |
| `disable_maxstate` | DISABLE MAXSTATE | yes | powercfg 2 | powercfg 2 | setting | yes | no |
| `disable_minstate` | DISABLE MINSTATE | yes | powercfg 2 | powercfg 2 | setting | yes | no |
| `disable_mitigations` | DISABLE MITIGATIONS | yes | registry 2 | registry-delete 2 | registry | yes | yes |
| `disable_pwrthrottle` | DISABLE PWRTHROTTLE | yes | registry 1 | registry-delete 1 | registry | yes | no |
| `disable_virt` | DISABLE VIRT | yes | registry 1 | registry-delete 1 | registry | yes | yes |
| `disable_sechealth` | DISABLE SECHEALTH | yes | service 2 | service 2 | setting | yes | yes |
| `disable_speech` | DISABLE SPEECH | no | registry 1 | registry 1 | registry | yes | no |
| `disable_copilot` | DISABLE COPILOT | no | registry 1 | registry-delete 1 | registry | yes | no |
| `disable_recall` | DISABLE RECALL | yes | registry 1 | registry-delete 2 | registry | yes | no |
| `disable_widgets_win11` | DISABLE WIDGETS WIN11 | yes | registry 1 | registry-delete 1 | registry | yes | no |
| `disable_edge_bg_win11` | DISABLE EDGE BACKGROUND WIN11 | yes | registry 1 | registry-delete 1 | registry | yes | no |
| `disable_onedrive_win11` | DISABLE ONEDRIVE WIN11 | yes | registry 1 | registry-delete 2 | registry | yes | no |
| `remove_teams` | REMOVE TEAMS | no | powershell 1 | — | command | no | yes |
| `remove_phone_link` | REMOVE PHONE LINK | no | powershell 1 | — | command | no | yes |
| `disable_spotlight` | DISABLE SPOTLIGHT | no | registry 1 | registry 1 | registry | yes | no |
| `disable_suggested_content` | DISABLE SUGGESTED CONTENT | no | registry 1 | registry 1 | registry | yes | no |
| `disable_stickers` | DISABLE STICKERS | yes | registry 1 | registry-delete 1 | registry | yes | no |
| `disable_tabs_explorer` | DISABLE TABS EXPLORER | no | registry 1 | registry 1 | registry | yes | no |
| `remove_chat` | REMOVE CHAT | yes | registry 1 | registry-delete 1 | registry | yes | no |
| `remove_dev_home` | REMOVE DEV HOME | no | powershell 1 | — | command | no | yes |
| `disable_co_creator` | DISABLE CO CREATOR | no | registry 1 | registry 1 | registry | yes | no |
| `enable_compact_mode` | ENABLE COMPACT MODE | no | registry 1 | registry 1 | registry | yes | no |
| `left_align_taskbar_win11` | LEFT ALIGN TASKBAR WIN11 | no | registry 1 | registry 1 | registry | yes | no |
| `disable_start_recommended` | DISABLE START RECOMMENDED | no | registry 1 | registry 1 | registry | yes | no |
| `disable_snap_layouts` | DISABLE SNAP LAYOUTS | no | registry 1 | registry 1 | registry | yes | no |
| `disable_search_highlights` | DISABLE SEARCH HIGHLIGHTS | no | registry 1 | registry 1 | registry | yes | no |
| `disable_animations` | DISABLE ANIMATIONS | no | registry 2 | registry 2 | registry | yes | no |
| `disable_transparency` | DISABLE TRANSPARENCY | no | registry 1 | registry 1 | registry | yes | no |
| `disable_shadows` | DISABLE WINDOW SHADOWS | no | registry 1 | registry-delete 1 | registry | yes | no |
| `disable_snap` | DISABLE WINDOW SNAP | no | registry 2 | registry 2 | registry | yes | no |
| `performance_mode` | PERFORMANCE MODE | no | registry 1 | registry 1 | registry | yes | no |
| `disable_thumb_preview` | DISABLE THUMBNAIL PREVIEW | no | registry 1 | registry 1 | registry | yes | no |
| `disable_aero_peek` | DISABLE AERO PEEK | no | registry 1 | registry 1 | registry | yes | no |
| `disable_menu_anim` | DISABLE MENU ANIMATIONS | no | registry 1 | registry 1 | registry | yes | no |
| `disable_combo_anim` | DISABLE COMBOBOX ANIMATION | no | registry 1 | registry-delete 1 | registry | yes | no |
| `disable_tooltip_anim` | DISABLE TOOLTIP ANIMATION | no | registry 1 | registry 1 | registry | yes | no |
| `disable_cursor_shadow` | DISABLE CURSOR SHADOW | no | registry 1 | registry 1 | registry | yes | no |
| `disable_listbox_smooth` | DISABLE LISTBOX SMOOTH SCROLL | no | registry 1 | registry 1 | registry | yes | no |
| `disable_font_smoothing` | DISABLE FONT SMOOTHING | no | registry 1 | registry 1 | registry | yes | no |
| `disable_taskbar_glow` | DISABLE TASKBAR GLOW | no | registry 1 | registry-delete 1 | registry | yes | no |
| `disable_window_border` | DISABLE WINDOW BORDER SHADOW | no | registry 1 | registry 1 | registry | yes | no |
| `best_performance` | SET VISUAL EFFECTS TO BEST PERFORMANCE | no | registry 7 | registry 7 | registry | yes | no |
| `enable_end_task` | ENABLE END TASK WITH RIGHT CLICK | no | registry 1 | registry-delete 1 | registry | yes | no |
| `disable_folder_discovery` | DISABLE AUTOMATIC FOLDER DISCOVERY | no | registry 1 | registry-delete 1 | registry | yes | no |
| `disable_home_gallery` | DISABLE FILE EXPLORER HOME & GALLERY | no | registry 2 | registry-delete 2 | registry | yes | no |
| `enable_classic_menu` | ENABLE RIGHT-CLICK CLASSIC MENU | no | registry 1 | registry-delete 1 | registry | yes | no |
| `enable_start_layout` | ENABLE START MENU PREVIOUS LAYOUT | no | registry 1 | registry-delete 1 | registry | yes | no |
| `disable_start_bing` | DISABLE START MENU BING SEARCH | no | registry 1 | registry-delete 1 | registry | yes | no |
| `enable_dark_theme` | ENABLE DARK THEME | no | registry 2 | registry 2 | registry | yes | no |
| `set_taskbar_left` | SET TASKBAR ICONS LEFT | no | registry 1 | registry 1 | registry | yes | no |
| `hide_taskbar_search` | HIDE TASKBAR SEARCH ICON | no | registry 1 | registry 1 | registry | yes | no |
| `hide_taskbar_taskview` | HIDE TASKBAR TASK VIEW ICON | no | registry 1 | registry 1 | registry | yes | no |
| `enable_numlock` | ENABLE NUM LOCK ON STARTUP | no | registry 1 | registry 1 | registry | yes | no |
| `enable_scrollbars` | ENABLE SCROLLBARS ALWAYS VISIBLE | no | registry 1 | registry 1 | registry | yes | no |
| `disable_sticky_keys` | DISABLE STICKY KEYS | no | registry 1 | registry 1 | registry | yes | no |
| `enable_battery_pct` | ENABLE BATTERY PERCENTAGE | no | registry 1 | registry-delete 1 | registry | yes | no |
| `set_services_manual` | SET SERVICES TO MANUAL | yes | service 14 | service 14 | setting | yes | no |
| `debloat_edge` | DEBLOAT MICROSOFT EDGE | yes | registry 20 | registry-delete 20 | registry | yes | yes |
| `remove_edge` | REMOVE MICROSOFT EDGE | yes | powershell 1 | — | command | no | yes |
| `remove_onedrive` | REMOVE MICROSOFT ONEDRIVE | yes | powershell 1, registry 2 | — | command | no | yes |
| `disable_wpbt` | DISABLE WPBT | yes | registry 1 | registry-delete 1 | registry | yes | no |
| `disable_razer_auto` | DISABLE RAZER AUTO-INSTALL | yes | registry 1 | registry-delete 1 | registry | yes | no |
| `disable_svchost_splitting` | DISABLE SVCHOST SPLITTING | yes | powershell 1 | registry 1 | command | yes | no |
| `disable_bitlocker` | DISABLE BITLOCKER | yes | powershell 1 | — | command | no | yes |
| `disable_reserved_storage` | DISABLE RESERVED STORAGE | yes | process 1 | process 1 | setting | yes | no |
| `prevent_device_companion` | PREVENT DEVICE COMPANION APPS | yes | registry 1 | registry-delete 1 | registry | yes | no |
| `disable_delivery_optimization` | DISABLE DELIVERY OPTIMIZATION | yes | registry 1 | registry-delete 1 | registry | yes | no |

## GAMING OPTIMIZATIONS (`gaming`, 15 tweaks)

| Id | Name | Admin | Apply | General undo | Check | Undo | Asks |
|---|---|---|---|---|---|---|---|
| `timer_resolution` | TIMER RESOLUTION | yes | process 2 | process 2 | setting | yes | no |
| `game_mode` | ENABLE GAME MODE | no | registry 1 | registry 1 | registry | yes | no |
| `hags` | ENABLE HAGS | yes | registry 1 | registry-delete 1 | registry | yes | no |
| `disable_fullscreen_optimizations` | DISABLE FULLSCREEN OPTIMIZATIONS | no | registry 2 | registry 2 | registry | yes | no |
| `disable_game_dvr` | DISABLE GAME DVR | yes | registry 1 | registry-delete 1 | registry | yes | no |
| `disable_game_bar` | DISABLE GAME BAR | yes | registry 1 | registry-delete 1 | registry | yes | no |
| `disable_memory_integrity` | DISABLE MEMORY INTEGRITY | yes | registry 1 | registry-delete 1 | registry | yes | yes |
| `disable_vbs` | DISABLE VBS | yes | registry 1 | registry-delete 1 | registry | yes | yes |
| `enable_vrr` | ENABLE VRR | yes | registry 1 | registry-delete 1 | registry | yes | no |
| `optimize_games` | OPTIMIZE GAMES | yes | process 1 | process 1 | setting | yes | no |
| `msi_mode` | ENABLE MSI MODE | yes | registry 1 | — | setting | saved state only | no |
| `disable_hpet` | DISABLE HPET | yes | process 2 | process 2 | setting | yes | no |
| `disable_spectre_meltdown` | DISABLE SPECTRE MELTDOWN | yes | registry 2 | registry-delete 2 | registry | yes | yes |
| `disable_tpm` | DISABLE TPM | yes | registry 1 | registry-delete 1 | registry | yes | yes |
| `disable_prefetch` | DISABLE PREFETCH | yes | registry 1 | registry 1 | registry | yes | no |

## GPU CONFIGURATIONS (`gpu`, 28 tweaks)

| Id | Name | Admin | Apply | General undo | Check | Undo | Asks |
|---|---|---|---|---|---|---|---|
| `gpu_perf_mode` | GPU PERFORMANCE MODE | yes | registry 1 | registry-delete 1 | registry | yes | no |
| `disable_fxaa` | DISABLE POST-PROCESS FX | no | registry 1 | registry-delete 1 | registry | yes | no |
| `disable_gpu_power_save` | DISABLE GPU POWER SAVING | yes | powercfg 2 | powercfg 2 | setting | yes | no |
| `disable_vsync` | DISABLE VSYNC | no | registry 1 | registry-delete 1 | registry | yes | no |
| `gpu_priority` | GPU PRIORITY MODE | yes | registry 1 | registry-delete 1 | registry | yes | no |
| `disable_gpu_timeout` | DISABLE GPU TIMEOUT | yes | registry 1 | registry-delete 1 | registry | yes | no |
| `force_multi_gpu` | FORCE MULTI-GPU MODE | yes | registry 1 | registry-delete 1 | registry | yes | no |
| `enable_gpu_accel` | ENABLE GPU ACCELERATION | no | registry 1 | registry-delete 1 | registry | yes | no |
| `gpu_tdr_delay` | GPU TDR DELAY EXTEND | yes | registry 1 | registry-delete 1 | registry | yes | no |
| `disable_storage_sense` | DISABLE STORAGE SENSE | yes | registry 1 | registry-delete 1 | registry | yes | no |
| `disable_tray_notifications` | DISABLE SYSTEM TRAY NOTIFICATIONS | no | registry 1 | registry-delete 1 | registry | yes | no |
| `enable_bsod_verbose` | ENABLE BSOD VERBOSE MODE | yes | registry 1 | registry-delete 1 | registry | yes | no |
| `enable_cross_device` | ENABLE CROSS-DEVICE RESUME | no | registry 1 | registry-delete 1 | registry | yes | no |
| `disable_logon_blur` | DISABLE LOGON ACRYLIC BLUR | yes | registry 1 | registry-delete 1 | registry | yes | no |
| `enable_logon_verbose` | ENABLE LOGON VERBOSE MODE | yes | registry 1 | registry-delete 1 | registry | yes | no |
| `disable_outlook_new` | DISABLE NEW OUTLOOK | no | registry 1 | registry-delete 1 | registry | yes | no |
| `disable_mouse_accel` | DISABLE MOUSE ACCELERATION | no | registry 3 | registry 3 | registry | yes | no |
| `disable_multiplane_overlay` | DISABLE MULTIPLANE OVERLAY (COMPATIBILITY) | yes | registry 1 | registry-delete 1 | registry | yes | no |
| `disable_s0_network` | DISABLE S0 SLEEP NETWORK | yes | registry 1 | registry-delete 1 | registry | yes | no |
| `enable_s3_sleep` | ENABLE S3 SLEEP (DISABLE S0) | yes | registry 1 | registry-delete 1 | registry | yes | no |
| `disable_settings_home` | DISABLE SETTINGS HOME PAGE | no | registry 1 | registry-delete 1 | registry | yes | no |
| `disable_fullscreen_opt` | DISABLE FULLSCREEN OPTIMIZATIONS | no | registry 2 | registry 2 | registry | yes | no |
| `set_utc_time` | SET TIME TO UTC | yes | registry 1 | registry-delete 1 | registry | yes | no |
| `disable_rdp_warnings` | DISABLE RDP UNSIGNED FILE WARNINGS | no | registry 1 | registry-delete 1 | registry | yes | yes |
| `disable_defender` | DISABLE WINDOWS DEFENDER | yes | registry 2 | registry-delete 2 | registry | yes | yes |
| `disable_firewall` | DISABLE WINDOWS FIREWALL | yes | process 1 | process 1 | setting | yes | yes |
| `disable_remote_assist` | DISABLE REMOTE ASSISTANCE | yes | registry 2 | registry 1 | registry | yes | no |
| `disable_multiplane_overlay_full` | DISABLE MULTIPLANE OVERLAY (FULL) | yes | registry 2 | registry-delete 2 | registry | yes | no |

## POWER & USB MANAGEMENT (`power`, 20 tweaks)

| Id | Name | Admin | Apply | General undo | Check | Undo | Asks |
|---|---|---|---|---|---|---|---|
| `disk_timeout` | DISABLE DISK TIMEOUT | yes | powercfg 2 | powercfg 2 | setting | yes | no |
| `display_timeout` | DISABLE DISPLAY TIMEOUT | yes | powercfg 2 | powercfg 2 | setting | yes | no |
| `ultimate_power` | ULTIMATE PERFORMANCE PLAN | yes | power-scheme 1 | powercfg 1 | setting | yes | no |
| `disable_wifi_sense` | DISABLE WIFI SENSING | yes | registry 1 | registry 1 | registry | yes | no |
| `disable_adaptive_bright` | DISABLE ADAPTIVE BRIGHTNESS | yes | powercfg 2 | powercfg 2 | setting | yes | no |
| `disable_hybrid_sleep` | DISABLE HYBRID SLEEP | yes | powercfg 3 | powercfg 3 | setting | yes | no |
| `power_button_action` | POWER BUTTON ACTION | yes | powercfg 2 | powercfg 2 | setting | yes | no |
| `lid_close_action` | LID CLOSE ACTION | yes | powercfg 2 | powercfg 2 | setting | yes | no |
| `disable_hiberboot` | DISABLE HIBERBOOT | yes | registry 1 | registry 1, powercfg 1 | registry | yes | no |
| `enable_fast_startup` | ENABLE FAST STARTUP | yes | registry 1 | registry 1 | registry | yes | no |
| `disable_wake_timers` | DISABLE WAKE TIMERS | yes | powercfg 2 | powercfg 2 | setting | yes | no |
| `disable_connected_standby` | DISABLE CONNECTED STANDBY | yes | registry 1 | registry-delete 1 | registry | yes | no |
| `disable_bw_saving` | DISABLE BANDWIDTH SAVING | yes | registry 1 | registry 1 | registry | yes | no |
| `disable_throttle_state` | DISABLE THROTTLE STATE | yes | powercfg 2 | powercfg 2 | setting | yes | no |
| `disable_usb_power_save` | DISABLE USB POWER SAVING | yes | powercfg 3 | powercfg 3 | setting | yes | no |
| `disable_selective_suspend` | DISABLE USB SELECTIVE SUSPEND | yes | registry 1 | registry-delete 1 | registry | yes | no |
| `usb_dma` | USB DMA PROTECTION | yes | registry 1 | registry-delete 1 | registry | yes | no |
| `disable_sleep` | DISABLE SLEEP MODE | yes | powercfg 3 | powercfg 3 | setting | yes | no |
| `disable_hibernate` | DISABLE HIBERNATION | yes | powercfg 1 | powercfg 1 | setting | yes | no |
| `disable_store_auto` | DISABLE STORE AUTO-UPDATE | yes | registry 1 | registry-delete 1 | registry | yes | yes |

## NETWORK & LATENCY (`network`, 12 tweaks)

| Id | Name | Admin | Apply | General undo | Check | Undo | Asks |
|---|---|---|---|---|---|---|---|
| `disable_teredo` | DISABLE TEREDO | yes | process 1 | process 1 | setting | yes | no |
| `disable_ipv6` | DISABLE IPV6 | yes | registry 1 | registry-delete 1 | registry | yes | no |
| `prefer_ipv4` | PREFER IPV4 OVER IPV6 | yes | registry 1 | registry-delete 1 | registry | yes | no |
| `disable_nagle` | DISABLE NAGLES ALGORITHM | yes | registry 1 | registry-delete 1 | setting | yes | no |
| `enable_tcp_nodelay` | ENABLE TCP NODELAY | yes | registry 1 | registry-delete 1 | registry | yes | no |
| `disable_rss` | DISABLE RSS | yes | process 1 | process 1 | setting | yes | no |
| `disable_rsc` | DISABLE RSC | yes | process 1 | process 1 | setting | yes | no |
| `disable_autotuninglevel` | DISABLE AUTOTUNINGLEVEL | yes | process 1 | process 1 | setting | yes | no |
| `disable_qos` | DISABLE QOS PACKET SCHEDULER | yes | registry 1 | registry-delete 1 | registry | yes | no |
| `use_cloudflare_dns` | USE CLOUDFLARE DNS | no | powershell 1 | powershell 1 | command | yes | no |
| `disable_ecn` | DISABLE ECN | yes | process 1 | process 1 | setting | yes | no |
| `disable_timestamps` | DISABLE TCP TIMESTAMPS | yes | process 1 | process 1 | setting | yes | no |

## PRIVACY SETTINGS (`privacy`, 29 tweaks)

| Id | Name | Admin | Apply | General undo | Check | Undo | Asks |
|---|---|---|---|---|---|---|---|
| `privacy_location` | DISABLE LOCATION ACCESS | no | registry 1 | registry 1 | registry | yes | no |
| `privacy_camera` | DISABLE CAMERA ACCESS | no | registry 1 | registry 1 | registry | yes | no |
| `privacy_microphone` | DISABLE MICROPHONE ACCESS | no | registry 1 | registry 1 | registry | yes | no |
| `privacy_notifications` | DISABLE NOTIFICATIONS ACCESS | no | registry 1 | registry 1 | registry | yes | no |
| `privacy_account_info` | DISABLE ACCOUNT INFO ACCESS | no | registry 1 | registry 1 | registry | yes | no |
| `privacy_contacts` | DISABLE CONTACTS ACCESS | no | registry 1 | registry 1 | registry | yes | no |
| `privacy_calendar` | DISABLE CALENDAR ACCESS | no | registry 1 | registry 1 | registry | yes | no |
| `privacy_phone_calls` | DISABLE PHONE CALLS ACCESS | no | registry 1 | registry 1 | registry | yes | no |
| `privacy_call_history` | DISABLE CALL HISTORY ACCESS | no | registry 1 | registry 1 | registry | yes | no |
| `privacy_email` | DISABLE EMAIL ACCESS | no | registry 1 | registry 1 | registry | yes | no |
| `privacy_tasks` | DISABLE TASKS ACCESS | no | registry 1 | registry 1 | registry | yes | no |
| `privacy_messaging` | DISABLE MESSAGING ACCESS | no | registry 1 | registry 1 | registry | yes | no |
| `privacy_radios` | DISABLE RADIOS ACCESS | no | registry 1 | registry 1 | registry | yes | no |
| `privacy_bluetooth` | DISABLE BLUETOOTH SYNC ACCESS | no | registry 1 | registry 1 | registry | yes | no |
| `privacy_app_diagnostics` | DISABLE APP DIAGNOSTICS ACCESS | no | registry 1 | registry 1 | registry | yes | no |
| `privacy_documents` | DISABLE DOCUMENTS LIBRARY ACCESS | no | registry 1 | registry 1 | registry | yes | no |
| `privacy_pictures` | DISABLE PICTURES LIBRARY ACCESS | no | registry 1 | registry 1 | registry | yes | no |
| `privacy_videos` | DISABLE VIDEOS LIBRARY ACCESS | no | registry 1 | registry 1 | registry | yes | no |
| `privacy_filesystem` | DISABLE FILE SYSTEM ACCESS | no | registry 1 | registry 1 | registry | yes | no |
| `privacy_eyetracker` | DISABLE EYE TRACKER ACCESS | no | registry 1 | registry 1 | registry | yes | no |
| `privacy_activity` | DISABLE ACTIVITY HISTORY ACCESS | no | registry 1 | registry 1 | registry | yes | no |
| `privacy_screenshots` | DISABLE SCREENSHOT BORDER ACCESS | no | registry 1 | registry 1 | registry | yes | no |
| `privacy_background_apps` | DISABLE BACKGROUND APPS | no | registry 1 | registry-delete 1 | registry | yes | no |
| `disable_activity_history` | DISABLE ACTIVITY HISTORY | yes | registry 3 | registry-delete 3 | registry | yes | no |
| `disable_store_search` | DISABLE STORE RECOMMENDED SEARCH | no | registry 1 | registry-delete 1 | registry | yes | no |
| `disable_location_tracking` | DISABLE LOCATION TRACKING | yes | registry 2, service 1 | registry-delete 1, registry 1, service 1 | setting | yes | no |
| `disable_consumer_features` | DISABLE CONSUMER FEATURES | no | registry 12 | registry 12 | registry | yes | no |
| `enable_adobe_block` | ENABLE ADOBE URL BLOCK LIST | yes | registry 3 | registry-delete 3 | registry | yes | no |
| `disable_windows_ai` | DISABLE & REMOVE WINDOWS AI | yes | registry 4, service 1, powershell 1 | registry-delete 4 | command | settings only | yes |

## PERSONALIZE & APPEARANCE (`personalize`, 21 tweaks)

| Id | Name | Admin | Apply | General undo | Check | Undo | Asks |
|---|---|---|---|---|---|---|---|
| `tb_tint` | TASKBAR & START ACCENT TINT | no | registry 1 | registry 1 | registry | yes | no |
| `dwm_tint` | DWM ACCENT MIRROR FLAG | no | registry 1 | registry 1 | registry | yes | no |
| `accent_blue` | ACCENT COLOR: WINDOWS BLUE | no | accent 1 | accent 1 | setting | yes | no |
| `accent_teal` | ACCENT COLOR: TEAL | no | accent 1 | accent 1 | setting | yes | no |
| `accent_green` | ACCENT COLOR: GREEN | no | accent 1 | accent 1 | setting | yes | no |
| `accent_lime` | ACCENT COLOR: LIME | no | accent 1 | accent 1 | setting | yes | no |
| `accent_gold` | ACCENT COLOR: GOLD | no | accent 1 | accent 1 | setting | yes | no |
| `accent_orange` | ACCENT COLOR: ORANGE | no | accent 1 | accent 1 | setting | yes | no |
| `accent_red` | ACCENT COLOR: RED | no | accent 1 | accent 1 | setting | yes | no |
| `accent_pink` | ACCENT COLOR: PINK | no | accent 1 | accent 1 | setting | yes | no |
| `accent_purple` | ACCENT COLOR: PURPLE | no | accent 1 | accent 1 | setting | yes | no |
| `accent_gray` | ACCENT COLOR: GRAPHITE | no | accent 1 | accent 1 | setting | yes | no |
| `small_icons` | SMALL TASKBAR BUTTONS | no | registry 1, restart-explorer 1 | registry 1, restart-explorer 1 | setting | yes | no |
| `taskbar_no_combine` | TASKBAR: NEVER COMBINE BUTTONS | no | registry 1 | registry 1 | registry | yes | no |
| `clock_seconds` | CLOCK WITH SECONDS | no | registry 1 | registry-delete 1 | registry | yes | no |
| `tray_all_icons` | TRAY: ALWAYS SHOW ALL ICONS | no | registry 1 | registry 1 | registry | yes | no |
| `start_recent` | START: RECENTLY OPENED ITEMS | no | registry 1 | registry 1 | registry | yes | no |
| `start_frequent` | START: MOST USED APPS | no | registry 1 | registry 1 | registry | yes | no |
| `desk_thispc` | DESKTOP ICON: THIS PC | no | registry 1 | registry 1 | registry | yes | no |
| `desk_recyclebin` | DESKTOP ICON: RECYCLE BIN | no | registry 1 | registry 1 | registry | yes | no |
| `desk_userfiles` | DESKTOP ICON: USER'S FILES | no | registry 1 | registry 1 | registry | yes | no |

## BRAVE BROWSER DEBLOAT (`brave`, 19 tweaks)

| Id | Name | Admin | Apply | General undo | Check | Undo | Asks |
|---|---|---|---|---|---|---|---|
| `disable_rewards` | DISABLE BRAVE REWARDS | yes | registry 1 | registry-delete 1 | registry | yes | no |
| `disable_wallet` | DISABLE BRAVE WALLET | yes | registry 1 | registry-delete 1 | registry | yes | no |
| `disable_vpn` | DISABLE BRAVE VPN | yes | registry 1 | registry-delete 1 | registry | yes | no |
| `disable_ai_chat` | DISABLE BRAVE AI CHAT | yes | registry 1 | registry-delete 1 | registry | yes | no |
| `disable_stats_ping` | DISABLE BRAVE STATS PING | yes | registry 1 | registry-delete 1 | registry | yes | no |
| `disable_metrics` | DISABLE METRICS REPORTING | yes | registry 1 | registry-delete 1 | registry | yes | no |
| `disable_search_suggest` | DISABLE SEARCH SUGGESTIONS | yes | registry 1 | registry-delete 1 | registry | yes | no |
| `disable_error_pages` | DISABLE ALTERNATE ERROR PAGES | yes | registry 1 | registry-delete 1 | registry | yes | no |
| `disable_network_prediction` | DISABLE NETWORK PREDICTION | yes | registry 1 | registry-delete 1 | registry | yes | no |
| `disable_background_mode` | DISABLE BACKGROUND MODE | yes | registry 1 | registry-delete 1 | registry | yes | no |
| `disable_sync` | DISABLE SYNC | yes | registry 1 | registry-delete 1 | registry | yes | no |
| `disable_password_manager` | DISABLE PASSWORD MANAGER | yes | registry 1 | registry-delete 1 | registry | yes | no |
| `disable_autofill_address` | DISABLE AUTOFILL ADDRESS | yes | registry 1 | registry-delete 1 | registry | yes | no |
| `disable_autofill_card` | DISABLE AUTOFILL CREDIT CARD | yes | registry 1 | registry-delete 1 | registry | yes | no |
| `set_homepage_newtab` | SET HOMEPAGE TO NEW TAB | yes | registry 1 | registry-delete 1 | registry | yes | no |
| `set_restore_newtab` | SET RESTORE ON STARTUP TO NEW TAB | yes | registry 1 | registry-delete 1 | registry | yes | no |
| `enable_safe_browsing` | ENABLE SAFE BROWSING | yes | registry 1 | registry-delete 1 | registry | yes | no |
| `enable_https_only` | ENABLE HTTPS ONLY MODE | yes | registry 1 | registry-delete 1 | registry | yes | no |
| `apply_all_debloat` | APPLY ALL DEBLOAT SETTINGS | yes | registry 18 | registry-delete 18 | registry | yes | no |

Total: 234 tweaks on 8 pages.
