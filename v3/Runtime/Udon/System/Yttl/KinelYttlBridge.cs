using System;
using Kinel.VideoPlayer.V3.Scripts.Attribute;
using Kinel.VideoPlayer.V3.Udon.System;
using UnityEngine;
using VRC.SDKBase;

namespace Kinel.VideoPlayer.V3.Udon.Yttl
{
    [KinelModule(KinelModuleCategory.Feature, "VideoTitleViewer", 80)]
    public class KinelYttlBridge : KinelVideoListener
    {
        [SerializeField] private KinelPlayerController controller;
        [SerializeField] private YttlManager manager;
        private VRCUrl _titleUrl;

        protected String author;
        protected String title;
        protected String viewCount;
        protected String description;

        public String Author
        {
            get => author;
            private set => author = value;
        }

        public String Title
        {
            get => title;
            private set => title = value;
        }

        public String ViewCount
        {
            get => viewCount;
            private set => viewCount = value;
        }

        public String Description
        {
            get => description;
            private set => description = value;
        }

        public void Start()
        {
            controller.AddListener(this);
            manager.listener = this;
        }

        public override void OnKinelLoadUrl(VRCUrl url)
        {
            // ループ・再開時の Play 通知では取得しない。同じ動画の再読み込みでは表示だけ更新する。
            if (_titleUrl != null && _titleUrl.Equals(url))
            {
                controller.OnKinelYttlDataLoaded();
                return;
            }

            _titleUrl = null;
            manager.LoadData(url, this);
        }

        public void Yttl_OnDataLoaded()
        {
            _titleUrl = string.IsNullOrEmpty(title) ? null : manager.url;
            controller.OnKinelYttlDataLoaded();
        }
    }
}