(() => {
    if (window.__mediaQA || !["www.youtube.com","www.dailymotion.com","geo.dailymotion.com","dai.ly","ok.ru","rumble.com"].includes(location.hostname)) return;
    window.__mediaQA = true;
    const youtube = location.hostname === "www.youtube.com";
    const started = performance.now();
    if (top === window && location.hostname.endsWith(".dailymotion.com")) {
        addEventListener("message",event=>{
            if (event.origin !== "https://geo.dailymotion.com" || typeof event.data !== "string" || !event.data.startsWith("MEDIA {")) return;
            document.title = event.data.slice(0,700);
        });
    }
    let playingAt, requested, previous, skew, lastFrame;
    const timer = setInterval(() => {
        const seconds = Math.round((performance.now()-started)/1000);
        const roots = [document];
        if (!youtube) for (const root of roots) {
            for (const node of root.querySelectorAll("*")) if (node.shadowRoot && roots.length < 50) roots.push(node.shadowRoot);
        }
        const all = selector => roots.flatMap(root=>[...root.querySelectorAll(selector)]);
        // IGNORE HIDDEN STORYBOARD TRACKS EVEN WHEN THEY LOAD FIRST.
        const p = document.querySelector("#movie_player");
        const video = p?.querySelector("video.html5-main-video") ?? all("video").filter(v => v.clientWidth && v.clientHeight)
            .sort((a,b) => b.clientWidth*b.clientHeight-a.clientWidth*a.clientHeight || b.readyState-a.readyState)[0];
        const ad = !!p?.classList.contains("ad-showing");
        if (video && video !== previous && (youtube || video.videoHeight >= 240)) {
            previous = video;
            video.volume = 0.08;
            video.muted = false;
            video.play().catch(()=>{
                video.muted = true;
                video.play().catch(()=>{});
            });
            if (video.requestVideoFrameCallback) {
                const sample = (_,frame) => {
                    if (video !== previous) return;
                    skew = Math.round(1000*(frame.mediaTime-video.currentTime));
                    lastFrame = performance.now();
                    video.requestVideoFrameCallback(sample);
                };
                video.requestVideoFrameCallback(sample);
            }
        }
        const levels = p?.getAvailableQualityLevels?.() || [];
        if (!ad && video?.currentTime > 0 && !playingAt) playingAt = seconds;
        const elapsed = seconds-(playingAt ?? seconds);
        const target = elapsed < 24 ? "hd1080" : elapsed < 52 ? "hd2160" : "hd1080";
        if (youtube && !ad && levels.includes(target) && requested !== target) {
            p.setPlaybackQualityRange?.(target,target);
            p.setPlaybackQuality?.(target);
            requested = target;
        }
        if (!youtube && seconds >= 4 && !window.__qaPlay && !video?.currentTime) {
            const play = all("button.button_play, .vid_play, .bigPlayUI .play_svg, .bigPlayUI, .bigPlay, .bigPlayButton, .playButton, [aria-label=Play], [aria-label=Reproducir], [data-testid=play-button], .vjs-big-play-button").find(e=>e.clientWidth>0 && e.clientHeight>0);
            if (play) { window.__qaPlay=true; play.click(); }
        }
        if (!youtube && video && !video.currentTime && video.paused && seconds>8 && !window.__retryQA) {
            window.__retryQA = true;
            video.muted=true;
            video.play().catch(e=>window.__failureQA=e.name);
        }
        const q = video?.getVideoPlaybackQuality?.();
        const data = {site:location.hostname,iframes:document.querySelectorAll("iframe").length,videos:all("video").length,play:!!window.__qaPlay,seconds,ad,requested,actual:p?.getPlaybackQuality?.(),
            width:video?.videoWidth,height:video?.videoHeight,time:video?.currentTime,frames:q?.totalVideoFrames,dropped:q?.droppedVideoFrames,
            ended:video?.ended,duration:video?.duration,paused:video?.paused,muted:video?.muted,volume:video?.volume,audioTracks:video?.audioTracks?.length,
            ready:video?.readyState,err:video?.error?.code,
            mediaClockDeltaMs:performance.now()-lastFrame<500 ? skew : null,fullscreen:!!document.fullscreenElement};
        if (youtube) {
            data.levels = levels;
            const r = p?.querySelector(".ytp-fullscreen-button")?.getBoundingClientRect();
            const v = video?.getBoundingClientRect();
            data.viewport = [innerWidth,innerHeight];
            data.rect = v && [v.x,v.y,v.width,v.height].map(Math.round);
            data.canFullscreen = document.fullscreenEnabled;
            data.owner = document.fullscreenElement?.tagName;
            if (r?.width && r.height) {
                const x = Math.round(r.x+r.width/2), y = Math.round(r.y+r.height/2);
                data.button = [x,y,!!document.elementFromPoint(x,y)?.closest(".ytp-fullscreen-button")];
            }
        }
        if (!youtube && !video?.currentTime) {

            data.source = video?.currentSrc?.split(":")[0];
            data.failure = window.__failureQA;
            data.network = video?.networkState;
        }
        if (window === top) document.title = "MEDIA " + JSON.stringify(data);
        else if (location.hostname==="geo.dailymotion.com") top.postMessage("MEDIA "+JSON.stringify(data),"https://www.dailymotion.com");
        if (seconds > (youtube ? 125 : 65)) clearInterval(timer);
    },2000);
})();
