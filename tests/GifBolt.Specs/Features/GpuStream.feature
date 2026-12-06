Feature: Uploading decoded pixels to the GPU texture

  Scenario: A player without a GPU backend refuses the upload
    Given the large GIF decoded for a software player
    Then uploading its pixels returns no texture
    And uploading nothing returns no texture
