package main

import (
	"encoding/json"
	"io"
	"os"
	"path/filepath"
	"strings"
)

// Never accept an arbitrary path from the launcher. Only previous version
// siblings of this data directory can supply read-only daily histories.
func marketFolderName(name string) bool {
	return len(name) == 8 && strings.HasPrefix(name, "Market") &&
		name[6] >= '0' && name[6] <= '9' && name[7] >= '0' && name[7] <= '9'
}

func plainFolder(path string) bool {
	info, err := os.Lstat(path)
	return err == nil && info.Mode().Type() == os.ModeDir && !cacheLink(info)
}

func barFolders(root string) []string {
	current := filepath.Join(root, "bars")
	if !plainFolder(root) || !plainFolder(current) {
		return nil
	}
	folders := []string{current}
	prior := os.Getenv("STOCKRADAR_PRIOR_MARKETS")
	name, parent := filepath.Base(root), filepath.Dir(root)
	if prior == "" || !marketFolderName(name) || !plainFolder(parent) {
		return folders
	}
	for _, earlier := range filepath.SplitList(prior) {
		if !marketFolderName(earlier) || earlier < "Market12" || earlier >= name {
			continue
		}
		old := filepath.Join(parent, earlier)
		bars := filepath.Join(old, "bars")
		if plainFolder(old) && plainFolder(bars) {
			folders = append(folders, bars)
			name = earlier
		}
	}
	return folders
}

// Older caches are consulted only for missing files. Damaged data in the
// current cache must be refreshed, never silently masked by an older price.
// Updated histories are persisted by the regular downloader in e.dir alone.
func cachedHistory(folders []string, id string) (History, bool) {
	const maxBytes = 128 << 10
	if !isMarketSymbol(id) {
		return History{}, false
	}
	for _, folder := range folders {
		path := filepath.Join(folder, id+".json")
		info, err := os.Lstat(path)
		if os.IsNotExist(err) {
			continue
		}
		if err != nil || !info.Mode().IsRegular() || cacheLink(info) || info.Size() < 2 || info.Size() > maxBytes {
			break
		}
		file, err := os.Open(path)
		if err != nil {
			break
		}
		data, err := io.ReadAll(io.LimitReader(file, maxBytes+1))
		file.Close()
		var h History
		if err != nil || len(data) > maxBytes || json.Unmarshal(data, &h) != nil ||
			h.Code != id || len(h.Bars) == 0 || len(h.Bars) > historyDepth {
			break
		}
		if _, err := checkDayBars(h.Bars); err == nil {
			return h, true
		}
		break
	}
	return History{}, false
}
